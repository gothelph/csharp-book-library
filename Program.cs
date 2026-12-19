using System.Globalization;
using System.Text;
using System.Text.Json;

Console.OutputEncoding = Encoding.UTF8;
if (args.Length < 2 || args[0] is "--help" or "-h")
{
    Console.WriteLine("dotnet run -- <catalog.json> add|list|borrow|return [аргументы]");
    return args.Length > 0 && args[0] is "--help" or "-h" ? 0 : 2;
}

try
{
    var path = Path.GetFullPath(args[0]);
    using var catalogLock = new FileStream(path + ".lock", FileMode.OpenOrCreate,
                                           FileAccess.ReadWrite, FileShare.None);
    var books = Catalog.Read(path);

    switch (args[1])
    {
        case "add" when args.Length == 4:
            var id = books.Count == 0 ? 1 : checked(books.Max(book => book.Id) + 1);
            books.Add(new Book(id, RequiredText(args[2]), RequiredText(args[3]), null));
            Catalog.Save(path, books);
            Console.WriteLine($"Добавлена книга #{id}.");
            break;
        case "borrow" when args.Length is 5 or 6:
            var index = FindBook(books, args[2]);
            if (books[index].Loan is not null)
                throw new InvalidOperationException("Книга уже выдана.");
            var due = ReadDate(args[4]);
            var given = args.Length == 6 ? ReadDate(args[5]) : Today();
            if (due < given)
                throw new FormatException("Срок возврата не может быть раньше даты выдачи.");
            books[index] = books[index] with { Loan = new Loan(RequiredText(args[3]), given, due) };
            Catalog.Save(path, books);
            Console.WriteLine($"Книга #{books[index].Id} выдана.");
            break;
        case "return" when args.Length == 3:
            var returned = FindBook(books, args[2]);
            if (books[returned].Loan is null)
                throw new InvalidOperationException("Книга уже в библиотеке.");
            books[returned] = books[returned] with { Loan = null };
            Catalog.Save(path, books);
            Console.WriteLine($"Книга #{books[returned].Id} возвращена.");
            break;
        case "list" when args.Length is 2 or 3:
            PrintBooks(books, args.Length == 3 ? args[2] : "all");
            break;
        default:
            throw new FormatException("Проверьте команду и её аргументы. Справка: --help.");
    }
    return 0;
}
catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException
                              or InvalidOperationException or FormatException or JsonException
                              or OverflowException)
{
    Console.Error.WriteLine($"Ошибка каталога: {error.Message}");
    return 1;
}

static string RequiredText(string text)
{
    var clean = text.Trim();
    if (clean.Length == 0 || clean.Any(char.IsControl))
        throw new FormatException("Название, автор и имя читателя должны быть непустыми однострочными строками.");
    return clean;
}

static int FindBook(List<Book> books, string text)
{
    if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
        throw new FormatException("Укажите числовой идентификатор книги.");
    var index = books.FindIndex(book => book.Id == id);
    if (index < 0)
        throw new InvalidOperationException($"Книга #{id} не найдена.");
    return index;
}

static DateOnly ReadDate(string value) =>
    DateOnly.ParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture);

static DateOnly Today() => DateOnly.FromDateTime(DateTime.Today);

static void PrintBooks(IEnumerable<Book> books, string filter)
{
    if (filter is not ("all" or "available" or "borrowed" or "overdue"))
        throw new FormatException("Фильтры: all, available, borrowed, overdue.");

    var today = Today();
    foreach (var book in books.OrderBy(book => book.Id))
    {
        var overdue = book.Loan is not null && book.Loan.Due < today;
        if (filter == "available" && book.Loan is not null ||
            filter == "borrowed" && book.Loan is null ||
            filter == "overdue" && !overdue)
            continue;
        var status = book.Loan is null
            ? "в наличии"
            : $"{book.Loan.Borrower}, до {book.Loan.Due:yyyy-MM-dd}" + (overdue ? " (просрочено)" : "");
        Console.WriteLine($"#{book.Id} | {book.Title} | {book.Author} | {status}");
    }
}

sealed record Loan(string Borrower, DateOnly Given, DateOnly Due);
sealed record Book(int Id, string Title, string Author, Loan? Loan);

static class Catalog
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static List<Book> Read(string path)
    {
        string json;
        try
        {
            json = File.ReadAllText(path, Encoding.UTF8);
        }
        catch (FileNotFoundException)
        {
            return [];
        }

        var books = JsonSerializer.Deserialize<List<Book>>(json);
        if (books is null ||
            books.Any(book => book is null || book.Id < 1 ||
                              string.IsNullOrWhiteSpace(book.Title) || string.IsNullOrWhiteSpace(book.Author) ||
                              book.Loan is { } loan &&
                              (string.IsNullOrWhiteSpace(loan.Borrower) || loan.Due < loan.Given)) ||
            books.Select(book => book.Id).Distinct().Count() != books.Count)
            throw new JsonException("Файл не содержит корректного списка книг.");
        return books;
    }

    public static void Save(string path, List<Book> books)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
            {
                JsonSerializer.Serialize(stream, books, Options);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
