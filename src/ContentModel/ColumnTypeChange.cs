namespace XperienceCommunity.AdminExtensions;

/// <summary>What happens to the existing values of a field when its data type or size changes.</summary>
internal enum ColumnChangeImpact
{
    /// <summary>Every existing value is kept.</summary>
    Safe,

    /// <summary>
    /// Values are kept, but SQL Server rejects the change if any existing value doesn't fit the new type or size.
    /// The import of that content type then fails and nothing is changed for it.
    /// </summary>
    MayFail,

    /// <summary>The change succeeds, but existing values are changed or lost.</summary>
    DataLoss,
}

internal sealed record ColumnChangeAssessment(ColumnChangeImpact Impact, string Message);

/// <summary>
/// Classifies a change of a field's data type or size. Kentico applies it with
/// <c>ALTER TABLE ... ALTER COLUMN</c>, so SQL Server converts the existing values in place:
/// widening conversions keep them, conversions that can't convert a value fail (and are rolled back),
/// and some conversions succeed while changing the values (for example 4.75 becomes 4).
/// </summary>
internal static class ColumnTypeChange
{
    private const string INTEGER = "integer";
    private const string LONG_INTEGER = "longinteger";
    private const string DECIMAL = "decimal";
    private const string DOUBLE = "double";
    private const string BOOLEAN = "boolean";
    private const string DATE_TIME = "datetime";
    private const string DATE = "date";
    private const string GUID = "guid";
    private const string TEXT = "text";
    private const string LONG_TEXT = "longtext";
    private const string RICH_TEXT = "richtexthtml";

    private static readonly HashSet<string> Numbers = new(StringComparer.OrdinalIgnoreCase) { INTEGER, LONG_INTEGER, DECIMAL, DOUBLE };

    /// <summary>Unlimited text columns (<c>nvarchar(max)</c>) holding plain text or HTML.</summary>
    private static readonly HashSet<string> LongTexts = new(StringComparer.OrdinalIgnoreCase) { LONG_TEXT, RICH_TEXT };

    /// <summary>Types whose values SQL Server can parse from text, if the text is valid.</summary>
    private static readonly HashSet<string> ParsedFromText = new(StringComparer.OrdinalIgnoreCase)
    {
        INTEGER, LONG_INTEGER, DECIMAL, DOUBLE, BOOLEAN, DATE_TIME, DATE, GUID,
    };

    /// <summary>The longest text representation of a value of each type, to check that a text column can hold it.</summary>
    private static readonly Dictionary<string, int> TextLength = new(StringComparer.OrdinalIgnoreCase)
    {
        [BOOLEAN] = 1,
        [INTEGER] = 11,
        [LONG_INTEGER] = 20,
        [DECIMAL] = 21,
        [DOUBLE] = 24,
        [DATE] = 10,
        [DATE_TIME] = 27,
        [GUID] = 36,
    };

    private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        [INTEGER] = "integer number",
        [LONG_INTEGER] = "long integer number",
        [DECIMAL] = "decimal number",
        [DOUBLE] = "floating-point number",
        [BOOLEAN] = "boolean (yes/no)",
        [DATE_TIME] = "date and time",
        [DATE] = "date",
        [GUID] = "unique identifier (GUID)",
        [TEXT] = "text",
        [LONG_TEXT] = "long text",
        [RICH_TEXT] = "rich text (HTML)",
        ["timespan"] = "time interval",
        ["binary"] = "binary",
        ["contentitemreference"] = "content items",
        ["contentitemasset"] = "content item asset",
        ["taxonomy"] = "taxonomy",
        ["webpages"] = "pages",
    };

    /// <summary>The name the admin shows for a data type (falls back to the stored name).</summary>
    public static string Name(string? type) => type is not null && Names.TryGetValue(type, out string? name) ? name : type ?? "(none)";

    /// <summary>
    /// Assesses a change of data type and/or size. Sizes are the <c>columnsize</c> attribute (text length, decimal precision);
    /// scales are the <c>columnprecision</c> attribute (decimal places).
    /// </summary>
    public static ColumnChangeAssessment Assess(string? fromType, string? fromSize, string? fromScale, string? toType, string? toSize, string? toScale)
    {
        string from = (fromType ?? string.Empty).ToLowerInvariant();
        string to = (toType ?? string.Empty).ToLowerInvariant();
        int? oldSize = ParseInt(fromSize);
        int? newSize = ParseInt(toSize);

        if (from == to)
        {
            return AssessSameType(from, oldSize, newSize, ParseInt(fromScale), ParseInt(toScale));
        }

        string change = $"The data type changes from {Name(from)} to {Name(to)}";

        // To text: everything SQL Server can represent as text is kept, if the column is long enough.
        if (LongTexts.Contains(to) && (from == TEXT || LongTexts.Contains(from) || TextLength.ContainsKey(from)))
        {
            return Safe($"{change}. Existing values are kept as text.");
        }

        if (to == TEXT && (LongTexts.Contains(from) || TextLength.ContainsKey(from)))
        {
            if (LongTexts.Contains(from))
            {
                return MayFail($"{change} ({newSize} characters). If an existing value is longer, the import of this content type fails and nothing is changed.");
            }

            return newSize is null || newSize >= TextLength[from]
                ? Safe($"{change}. Existing values are kept as text.")
                : MayFail($"{change} ({newSize} characters). If an existing value doesn't fit, the import of this content type fails and nothing is changed.");
        }

        // From text to a type SQL Server parses.
        if ((from == TEXT || LongTexts.Contains(from)) && ParsedFromText.Contains(to))
        {
            return MayFail($"{change}. Every existing value must be a valid {Name(to)}. If one isn't, the import of this content type fails and nothing is changed." +
                (to is DECIMAL or DOUBLE ? " Extra decimal places are rounded." : string.Empty));
        }

        // Between numbers and booleans.
        if (Numbers.Contains(from) || from == BOOLEAN)
        {
            var assessment = AssessNumeric(from, to, change);
            if (assessment is not null)
            {
                return assessment;
            }
        }

        // Between dates.
        if (from == DATE && to == DATE_TIME)
        {
            return Safe($"{change}. Existing values are kept, with the time set to midnight.");
        }

        if (from == DATE_TIME && to == DATE)
        {
            return DataLoss($"{change}. The time part of existing values is removed.");
        }

        return DataLoss($"{change}. SQL Server can't keep existing values across this change: they are converted, emptied, or no longer valid for the new type.");
    }

    private static ColumnChangeAssessment? AssessNumeric(string from, string to, string change) => (from, to) switch
    {
        (BOOLEAN, INTEGER or LONG_INTEGER or DECIMAL or DOUBLE) => Safe($"{change}. Existing values are kept as 1 (yes) and 0 (no)."),
        (INTEGER, LONG_INTEGER or DECIMAL or DOUBLE) => Safe($"{change}. Existing values are kept."),
        (LONG_INTEGER, DECIMAL) => MayFail($"{change}. If an existing value has too many digits for the decimal field, the import of this content type fails and nothing is changed."),
        (LONG_INTEGER, DOUBLE) => DataLoss($"{change}. Numbers with more than 15 digits are rounded."),
        (LONG_INTEGER, INTEGER) => MayFail($"{change}. If an existing value is outside the integer range (about ±2.1 billion), the import of this content type fails and nothing is changed."),
        (DECIMAL, DOUBLE) => Safe($"{change}. Existing values are kept (numbers with more than 15 significant digits are rounded)."),
        (DOUBLE, DECIMAL) => DataLoss($"{change}. Existing values are rounded to the field's decimal places; too large values make the import fail."),
        (DECIMAL or DOUBLE, INTEGER or LONG_INTEGER) => DataLoss($"{change}. The decimal part of existing values is cut off (4.75 becomes 4)."),
        (INTEGER or LONG_INTEGER or DECIMAL or DOUBLE, BOOLEAN) => DataLoss($"{change}. Every number other than 0 becomes yes (1)."),
        _ => null,
    };

    private static ColumnChangeAssessment AssessSameType(string type, int? oldSize, int? newSize, int? oldScale, int? newScale)
    {
        if (type == TEXT && oldSize is not null && newSize is not null && newSize < oldSize)
        {
            return MayFail($"The size decreases from {oldSize} to {newSize} characters. If an existing value is longer, the import of this content type fails and nothing is changed (values are never cut).");
        }

        if (type == DECIMAL)
        {
            if (oldScale is not null && newScale is not null && newScale < oldScale)
            {
                return DataLoss($"The decimal places decrease from {oldScale} to {newScale}: existing values are rounded.");
            }

            if (oldSize is not null && newSize is not null && newSize - (newScale ?? 0) < oldSize - (oldScale ?? 0))
            {
                return MayFail($"The precision decreases from {oldSize} to {newSize} digits. If an existing value doesn't fit, the import of this content type fails and nothing is changed.");
            }
        }

        return Safe(string.Empty);
    }

    private static int? ParseInt(string? value) => int.TryParse(value, out int result) ? result : null;

    private static ColumnChangeAssessment Safe(string message) => new(ColumnChangeImpact.Safe, message);

    private static ColumnChangeAssessment MayFail(string message) => new(ColumnChangeImpact.MayFail, message);

    private static ColumnChangeAssessment DataLoss(string message) => new(ColumnChangeImpact.DataLoss, message);
}
