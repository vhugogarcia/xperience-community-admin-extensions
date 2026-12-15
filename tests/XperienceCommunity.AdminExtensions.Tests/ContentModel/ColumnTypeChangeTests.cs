namespace XperienceCommunity.AdminExtensions.Tests.ContentModel;

/// <summary>
/// Data type and size changes. The rows marked "verified" were checked against SQL Server through a real import
/// (docs/content-model-import-export-tests.md, E-20 to E-25).
/// </summary>
[TestClass]
public sealed class ColumnTypeChangeTests
{
    private static ColumnChangeImpact Impact(string from, string? fromSize, string to, string? toSize, string? fromScale = null, string? toScale = null) =>
        ColumnTypeChange.Assess(from, fromSize, fromScale, to, toSize, toScale).Impact;

    [TestMethod]
    [DataRow("integer", null, "longinteger", null)] // verified: 42 kept
    [DataRow("text", "200", "longtext", null)] // verified: 'abc' kept
    [DataRow("longinteger", null, "text", "200")] // verified: 42 kept as '42'
    [DataRow("integer", null, "decimal", "19")]
    [DataRow("integer", null, "double", null)]
    [DataRow("boolean", null, "integer", null)]
    [DataRow("date", null, "datetime", null)]
    [DataRow("guid", null, "text", "36")]
    [DataRow("guid", null, "longtext", null)]
    [DataRow("longtext", null, "richtexthtml", null)]
    [DataRow("richtexthtml", null, "longtext", null)]
    [DataRow("decimal", "19", "double", null)]
    [DataRow("text", "100", "text", "200")]
    public void Safe(string from, string? fromSize, string to, string? toSize)
    {
        Assert.AreEqual(ColumnChangeImpact.Safe, Impact(from, fromSize, to, toSize));
    }

    [TestMethod]
    [DataRow("longtext", null, "integer", null)] // verified: 'abc' makes the import fail, nothing changed
    [DataRow("longtext", null, "text", "2")] // verified: 'abc' doesn't fit, the import fails, nothing changed
    [DataRow("text", "200", "text", "2")] // verified: '42' fits, the import succeeds
    [DataRow("text", "200", "guid", null)]
    [DataRow("text", "200", "datetime", null)]
    [DataRow("text", "200", "boolean", null)]
    [DataRow("longinteger", null, "integer", null)]
    [DataRow("longinteger", null, "decimal", "19")]
    [DataRow("guid", null, "text", "20")]
    [DataRow("datetime", null, "text", "10")]
    public void MayFail(string from, string? fromSize, string to, string? toSize)
    {
        Assert.AreEqual(ColumnChangeImpact.MayFail, Impact(from, fromSize, to, toSize));
    }

    [TestMethod]
    [DataRow("decimal", "19", "integer", null)] // verified: 4.75 became 4
    [DataRow("double", null, "longinteger", null)]
    [DataRow("double", null, "decimal", "19")]
    [DataRow("integer", null, "boolean", null)]
    [DataRow("longinteger", null, "double", null)]
    [DataRow("datetime", null, "date", null)]
    [DataRow("text", "200", "contentitemreference", null)]
    [DataRow("contentitemreference", null, "taxonomy", null)]
    [DataRow("binary", null, "text", "200")]
    [DataRow("integer", null, "datetime", null)]
    public void DataLoss(string from, string? fromSize, string to, string? toSize)
    {
        Assert.AreEqual(ColumnChangeImpact.DataLoss, Impact(from, fromSize, to, toSize));
    }

    [TestMethod]
    public void DecimalScaleDecrease_IsDataLoss()
    {
        Assert.AreEqual(ColumnChangeImpact.DataLoss, Impact("decimal", "19", "decimal", "19", fromScale: "4", toScale: "2"));
    }

    [TestMethod]
    public void DecimalPrecisionDecrease_MayFail()
    {
        Assert.AreEqual(ColumnChangeImpact.MayFail, Impact("decimal", "19", "decimal", "10", fromScale: "4", toScale: "4"));
    }

    [TestMethod]
    public void Message_UsesTheAdminNamesOfTheTypes()
    {
        string message = ColumnTypeChange.Assess("decimal", "19", "4", "integer", null, "0").Message;

        StringAssert.Contains(message, "from decimal number to integer number");
        StringAssert.Contains(message, "4.75 becomes 4");
    }

    [TestMethod]
    public void TypeNamesAreCaseInsensitive()
    {
        Assert.AreEqual(ColumnChangeImpact.Safe, Impact("Integer", null, "LongInteger", null));
    }
}
