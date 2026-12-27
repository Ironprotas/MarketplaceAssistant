using System.Globalization;
using CsvHelper;

namespace MarketplaceAssistant;

public static class SalesCsvReader
{
    private static readonly string[] RequiredHeaders = ["date", "sku", "orders", "revenue", "ad_spend", "stock"];

    public static List<SalesRow> Read(string path)
    {
        if (!File.Exists(path))
        {
            throw new SalesDataException($"Файл не найден: {path}");
        }

        using var stream = File.OpenRead(path);
        return Read(stream);
    }

    public static List<SalesRow> Read(Stream stream)
    {
        var options = new CsvReaderOptions
        {
            Separator = ',',
            TrimWhitespace = true,
            SkipEmptyLines = true,
            TrackLineNumbers = true,
            HasHeader = true
        };

        try
        {
            using var csv = CsvReader.Create(stream, options, leaveOpen: true);
            HashSet<string> headers;
            try
            {
                headers = RequiredHeaders
                    .Select(name =>
                    {
                        csv.GetFieldIndex(name);
                        return name;
                    })
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                foreach (var header in csv.Headers)
                {
                    headers.Add(header.Trim());
                }
            }
            catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException or CsvFormatException)
            {
                throw new SalesDataException("В CSV нет заголовка или обязательных столбцов.");
            }

            foreach (var required in RequiredHeaders)
            {
                if (!csv.Headers.Any(h => string.Equals(h.Trim(), required, StringComparison.OrdinalIgnoreCase)))
                {
                    throw new SalesDataException($"В CSV нет обязательного столбца {required}.");
                }
            }

            var rows = new List<SalesRow>();
            while (csv.Read())
            {
                var line = csv.LineNumber > 0 ? (int)csv.LineNumber : (int)csv.RowNumber + 1;
                rows.Add(ParseRow(csv, headers, line));
            }

            if (rows.Count == 0)
            {
                throw new SalesDataException("В CSV нет строк с продажами.");
            }

            ValidateDataset(rows);
            return rows;
        }
        catch (SalesDataException)
        {
            throw;
        }
        catch (CsvFormatException ex)
        {
            var line = ex.LineNumber > 0 ? $"Строка {ex.LineNumber}: " : "";
            throw new SalesDataException($"{line}некорректные данные CSV.");
        }
    }

    private static SalesRow ParseRow(CsvReader csv, HashSet<string> headers, int line)
    {
        var dateText = csv.GetString("date");
        var sku = csv.GetString("sku");
        var ordersText = csv.GetString("orders");
        var revenueText = csv.GetString("revenue");
        var adSpendText = csv.GetString("ad_spend");
        var stockText = csv.GetString("stock");
        var nameText = HasHeader(headers, "name") ? csv.GetString("name") : "";
        var costText = HasHeader(headers, "cost_price") ? csv.GetString("cost_price") : "";
        var commissionText = HasHeader(headers, "commission") ? csv.GetString("commission") : "";
        var logisticsText = HasHeader(headers, "logistics") ? csv.GetString("logistics") : "";

        if (string.IsNullOrWhiteSpace(dateText) ||
            string.IsNullOrWhiteSpace(sku) ||
            string.IsNullOrWhiteSpace(ordersText) ||
            string.IsNullOrWhiteSpace(revenueText) ||
            string.IsNullOrWhiteSpace(adSpendText) ||
            string.IsNullOrWhiteSpace(stockText))
        {
            throw new SalesDataException($"Строка {line}: не заполнены обязательные поля.");
        }

        if (!SkuRules.IsValid(sku))
        {
            throw new SalesDataException($"Строка {line}: SKU должен содержать только латинские буквы, цифры, дефис и подчёркивание, длина до {SkuRules.MaxLength} символов.");
        }

        if (!DateOnly.TryParseExact(dateText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            throw new SalesDataException($"Строка {line}: дата должна быть в формате ГГГГ-ММ-ДД.");
        }

        var orders = ParseInt(ordersText, line, "orders");
        var stock = ParseInt(stockText, line, "stock");
        var revenue = ParseDecimal(revenueText, line, "revenue");
        var adSpend = ParseDecimal(adSpendText, line, "ad_spend");
        var costPrice = ParseOptionalDecimal(costText, line, "cost_price");
        var commission = ParseOptionalDecimal(commissionText, line, "commission");
        var logistics = ParseOptionalDecimal(logisticsText, line, "logistics");

        if (orders < 0 || stock < 0 || revenue < 0 || adSpend < 0 ||
            costPrice < 0 || commission < 0 || logistics < 0)
        {
            throw new SalesDataException($"Строка {line}: отрицательные значения недопустимы.");
        }

        return new SalesRow
        {
            LineNumber = line,
            Date = date,
            Sku = sku,
            Orders = orders,
            Revenue = revenue,
            AdSpend = adSpend,
            Stock = stock,
            Name = string.IsNullOrWhiteSpace(nameText) ? sku : nameText,
            CostPrice = costPrice,
            Commission = commission,
            Logistics = logistics
        };
    }

    private static bool HasHeader(HashSet<string> headers, string name) =>
        headers.Contains(name) || headers.Any(h => string.Equals(h, name, StringComparison.OrdinalIgnoreCase));

    private static int ParseInt(string text, int line, string field)
    {
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
        {
            throw new SalesDataException($"Строка {line}: поле {field} должно быть целым числом.");
        }

        return value;
    }

    private static decimal ParseDecimal(string text, int line, string field)
    {
        if (!decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var value))
        {
            throw new SalesDataException($"Строка {line}: поле {field} должно быть числом с точкой.");
        }

        return value;
    }

    private static decimal? ParseOptionalDecimal(string text, int line, string field)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        return ParseDecimal(text, line, field);
    }

    private static void ValidateDataset(List<SalesRow> rows)
    {
        var duplicates = rows
            .GroupBy(r => (r.Date, r.Sku))
            .Where(g => g.Count() > 1)
            .Select(g => g.First())
            .ToList();

        if (duplicates.Count > 0)
        {
            var row = duplicates[0];
            throw new SalesDataException($"Строка {row.LineNumber}: повтор пары ({row.Date:yyyy-MM-dd}, {row.Sku}).");
        }

        var dates = rows.Select(r => r.Date).Distinct().OrderBy(d => d).ToList();
        if (dates.Count is < 2 or > 3)
        {
            throw new SalesDataException("Нужны два или три последовательных завершённых дня.");
        }

        for (var i = 1; i < dates.Count; i++)
        {
            if (dates[i] != dates[i - 1].AddDays(1))
            {
                throw new SalesDataException($"Даты не идут подряд: {dates[i - 1]:yyyy-MM-dd} и {dates[i]:yyyy-MM-dd}.");
            }
        }

        var skuByDate = dates.ToDictionary(
            date => date,
            date => rows.Where(r => r.Date == date).Select(r => r.Sku).ToHashSet(StringComparer.Ordinal));

        var expected = skuByDate[dates[0]];
        foreach (var date in dates)
        {
            foreach (var sku in expected)
            {
                if (!skuByDate[date].Contains(sku))
                {
                    throw new SalesDataException($"Нет строки для SKU {sku} за {date:yyyy-MM-dd}.");
                }
            }

            foreach (var sku in skuByDate[date])
            {
                if (!expected.Contains(sku))
                {
                    throw new SalesDataException($"Нет строки для SKU {sku} за {dates[0]:yyyy-MM-dd}.");
                }
            }
        }
    }
}
