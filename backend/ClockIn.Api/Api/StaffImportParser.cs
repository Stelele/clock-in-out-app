using System.Globalization;
using System.Text;
using ClosedXML.Excel;

namespace ClockIn.Api.Api;

public sealed record StaffImportRow(
    int Row,
    string? EcNumber,
    string? Name,
    string? Position,
    string Status,
    string? Warning = null);

public sealed record StaffImportInput(
    int Row,
    string? EcNumber,
    string? Name,
    string? Position,
    bool EcNumeric = false);

public sealed class UnsupportedImportFileException(string message) : Exception(message);

public sealed class InvalidImportFileException(string message, Exception? innerException = null)
    : Exception(message, innerException);

public static class StaffImportParser
{
    public const string StatusReady = "ready";
    public const string StatusDuplicate = "duplicate";
    public const string StatusMissingColumns = "missing-columns";
    public const string StatusNeedsReview = "needs-review";

    public const string NumericEcWarning =
        "EC number was read from a numeric cell; leading zeros may be lost. Format the EC column as text and re-upload.";

    private sealed record GridCell(string Text, bool IsNumeric);

    private sealed record GridRow(int RowNumber, IReadOnlyList<GridCell> Cells);

    private sealed record HeaderColumns(int? Ec, int? Name, int? Position);

    public static bool IsSupportedFileName(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return false;
        }

        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        return extension is ".csv" or ".xlsx";
    }

    public static IReadOnlyList<StaffImportRow> Parse(
        string fileName,
        Stream content,
        IReadOnlySet<string> existingEcNumbers)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(existingEcNumbers);

        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        return extension switch
        {
            ".csv" => ParseCsv(content, existingEcNumbers),
            ".xlsx" => ParseXlsx(content, existingEcNumbers),
            _ => throw new UnsupportedImportFileException(
                $"Unsupported file type '{extension}'. Upload a .csv or .xlsx file."),
        };
    }

    public static IReadOnlyList<StaffImportRow> ParseCsv(
        Stream content,
        IReadOnlySet<string> existingEcNumbers)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(existingEcNumbers);

        using var reader = new StreamReader(content, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var records = ParseCsvRecords(reader.ReadToEnd());
        return ClassifyGrid(records, existingEcNumbers);
    }

    public static IReadOnlyList<StaffImportRow> ParseXlsx(
        Stream content,
        IReadOnlySet<string> existingEcNumbers)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(existingEcNumbers);

        try
        {
            using var buffered = content.CanSeek ? null : new MemoryStream();
            if (buffered is not null)
            {
                content.CopyTo(buffered);
                buffered.Position = 0;
                content = buffered;
            }

            using var workbook = new XLWorkbook(content);
            var worksheet = workbook.Worksheets.FirstOrDefault()
                ?? throw new InvalidImportFileException("The workbook has no worksheets.");
            var lastColumn = worksheet.LastColumnUsed()?.ColumnNumber() ?? 0;
            if (lastColumn == 0)
            {
                return [];
            }

            var records = new List<GridRow>();
            foreach (var row in worksheet.RowsUsed())
            {
                var cells = new List<GridCell>(lastColumn);
                for (var column = 1; column <= lastColumn; column++)
                {
                    var cell = row.Cell(column);
                    var isBlank = cell.Value.IsBlank;
                    var text = isBlank
                        ? ""
                        : cell.GetFormattedString(CultureInfo.InvariantCulture);
                    var isNumeric = !isBlank
                        && cell.Value.IsNumber
                        && text.Length > 0
                        && text.All(char.IsDigit);
                    cells.Add(new GridCell(text, isNumeric));
                }

                if (cells.Any(cell => !string.IsNullOrWhiteSpace(cell.Text)))
                {
                    records.Add(new GridRow(row.RowNumber(), cells));
                }
            }

            return ClassifyGrid(records, existingEcNumbers);
        }
        catch (InvalidImportFileException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            throw new InvalidImportFileException("The file is not a valid .xlsx workbook.", ex);
        }
    }

    public static IReadOnlyList<StaffImportRow> ClassifyRows(
        IEnumerable<StaffImportInput> rows,
        IReadOnlySet<string> existingEcNumbers)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(existingEcNumbers);

        var taken = new HashSet<string>(existingEcNumbers, StringComparer.Ordinal);
        var result = new List<StaffImportRow>();
        foreach (var row in rows)
        {
            ArgumentNullException.ThrowIfNull(row);

            var ecNumber = TrimOrNull(row.EcNumber);
            var name = TrimOrNull(row.Name);
            var position = TrimOrNull(row.Position);

            string status;
            string? warning = null;
            if (ecNumber is null || name is null || position is null)
            {
                status = StatusMissingColumns;
            }
            else if (row.EcNumeric)
            {
                status = StatusNeedsReview;
                warning = NumericEcWarning;
            }
            else if (!taken.Add(ecNumber))
            {
                status = StatusDuplicate;
            }
            else
            {
                status = StatusReady;
            }

            result.Add(new StaffImportRow(row.Row, ecNumber, name, position, status, warning));
        }

        return result;
    }

    private static IReadOnlyList<StaffImportRow> ClassifyGrid(
        IReadOnlyList<GridRow> records,
        IReadOnlySet<string> existingEcNumbers)
    {
        if (records.Count == 0)
        {
            return [];
        }

        var headers = MapHeaders(records[0].Cells);
        var candidates = new List<StaffImportInput>(records.Count - 1);
        for (var i = 1; i < records.Count; i++)
        {
            var record = records[i];
            var ec = CellAt(record.Cells, headers.Ec);
            candidates.Add(new StaffImportInput(
                record.RowNumber,
                TrimOrNull(ec?.Text),
                ValueAt(record.Cells, headers.Name),
                ValueAt(record.Cells, headers.Position),
                ec?.IsNumeric == true));
        }

        return ClassifyRows(candidates, existingEcNumbers);
    }

    private static HeaderColumns MapHeaders(IReadOnlyList<GridCell> cells)
    {
        int? ec = null;
        int? name = null;
        int? position = null;

        for (var index = 0; index < cells.Count; index++)
        {
            var key = NormalizeHeader(cells[index].Text);
            if (key.Length == 0)
            {
                continue;
            }

            if (ec is null && key is "ec" or "ecnumber" or "ecno" or "ecnum")
            {
                ec = index;
            }
            else if (name is null && key is "name" or "fullname" or "staffname")
            {
                name = index;
            }
            else if (position is null && key is "position" or "jobtitle" or "designation")
            {
                position = index;
            }
        }

        return new HeaderColumns(ec, name, position);
    }

    private static string NormalizeHeader(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "";
        }

        var builder = new StringBuilder(value.Length);
        foreach (var character in value)
        {
            if (char.IsLetterOrDigit(character))
            {
                builder.Append(char.ToLowerInvariant(character));
            }
        }

        return builder.ToString();
    }

    private static GridCell? CellAt(IReadOnlyList<GridCell> cells, int? index)
    {
        if (index is null || index.Value >= cells.Count)
        {
            return null;
        }

        return cells[index.Value];
    }

    private static string? ValueAt(IReadOnlyList<GridCell> cells, int? index)
    {
        var cell = CellAt(cells, index);
        return cell is null ? null : TrimOrNull(cell.Text);
    }

    private static string? TrimOrNull(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim();
    }

    private static List<GridRow> ParseCsvRecords(string text)
    {
        var records = new List<GridRow>();
        if (text.Length > 0 && text[0] == '\uFEFF')
        {
            text = text[1..];
        }

        var record = new List<GridCell>();
        var field = new StringBuilder();
        var inQuotes = false;
        var fieldWasQuoted = false;
        var rowNumber = 0;
        var index = 0;

        void EndField()
        {
            record.Add(new GridCell(field.ToString(), IsNumeric: false));
            field.Clear();
            fieldWasQuoted = false;
        }

        void EndRecord()
        {
            EndField();
            rowNumber++;
            if (record.Any(cell => !string.IsNullOrWhiteSpace(cell.Text)))
            {
                records.Add(new GridRow(rowNumber, record));
            }

            record = new List<GridCell>();
        }

        while (index < text.Length)
        {
            var character = text[index];
            if (inQuotes)
            {
                if (character == '"')
                {
                    if (index + 1 < text.Length && text[index + 1] == '"')
                    {
                        field.Append('"');
                        index += 2;
                        continue;
                    }

                    inQuotes = false;
                    index++;
                    continue;
                }

                field.Append(character);
                index++;
                continue;
            }

            if (character == '"' && field.Length == 0 && !fieldWasQuoted)
            {
                inQuotes = true;
                fieldWasQuoted = true;
                index++;
                continue;
            }

            if (character == ',')
            {
                EndField();
                index++;
                continue;
            }

            if (character is '\r' or '\n')
            {
                EndRecord();
                if (character == '\r' && index + 1 < text.Length && text[index + 1] == '\n')
                {
                    index += 2;
                }
                else
                {
                    index++;
                }

                continue;
            }

            field.Append(character);
            index++;
        }

        if (field.Length > 0 || record.Count > 0 || fieldWasQuoted)
        {
            EndRecord();
        }

        return records;
    }
}
