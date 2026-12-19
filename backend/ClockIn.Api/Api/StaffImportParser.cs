using System.Globalization;
using System.Text;
using ClosedXML.Excel;

namespace ClockIn.Api.Api;

public sealed record StaffImportRow(
    int Row,
    string? EcNumber,
    string? Name,
    string? Position,
    string Status);

public sealed record StaffImportInput(
    int Row,
    string? EcNumber,
    string? Name,
    string? Position);

public sealed class UnsupportedImportFileException(string message) : Exception(message);

public sealed class InvalidImportFileException(string message, Exception? innerException = null)
    : Exception(message, innerException);

public static class StaffImportParser
{
    public const string StatusReady = "ready";
    public const string StatusDuplicate = "duplicate";
    public const string StatusMissingColumns = "missing-columns";

    private sealed record GridRow(int RowNumber, IReadOnlyList<string> Cells);

    private sealed record HeaderColumns(int? Ec, int? Name, int? Position);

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
                var cells = new List<string>(lastColumn);
                for (var column = 1; column <= lastColumn; column++)
                {
                    var cell = row.Cell(column);
                    cells.Add(
                        cell.Value.IsBlank
                            ? ""
                            : cell.GetFormattedString(CultureInfo.InvariantCulture));
                }

                if (cells.Any(value => !string.IsNullOrWhiteSpace(value)))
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
            if (ecNumber is null || name is null || position is null)
            {
                status = StatusMissingColumns;
            }
            else if (!taken.Add(ecNumber))
            {
                status = StatusDuplicate;
            }
            else
            {
                status = StatusReady;
            }

            result.Add(new StaffImportRow(row.Row, ecNumber, name, position, status));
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
            candidates.Add(new StaffImportInput(
                record.RowNumber,
                ValueAt(record.Cells, headers.Ec),
                ValueAt(record.Cells, headers.Name),
                ValueAt(record.Cells, headers.Position)));
        }

        return ClassifyRows(candidates, existingEcNumbers);
    }

    private static HeaderColumns MapHeaders(IReadOnlyList<string> cells)
    {
        int? ec = null;
        int? name = null;
        int? position = null;

        for (var index = 0; index < cells.Count; index++)
        {
            var key = NormalizeHeader(cells[index]);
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

    private static string? ValueAt(IReadOnlyList<string> cells, int? index)
    {
        if (index is null || index.Value >= cells.Count)
        {
            return null;
        }

        return TrimOrNull(cells[index.Value]);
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

        var record = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;
        var fieldWasQuoted = false;
        var rowNumber = 0;
        var index = 0;

        void EndField()
        {
            record.Add(field.ToString());
            field.Clear();
            fieldWasQuoted = false;
        }

        void EndRecord()
        {
            EndField();
            rowNumber++;
            if (record.Any(cell => !string.IsNullOrWhiteSpace(cell)))
            {
                records.Add(new GridRow(rowNumber, record));
            }

            record = new List<string>();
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
