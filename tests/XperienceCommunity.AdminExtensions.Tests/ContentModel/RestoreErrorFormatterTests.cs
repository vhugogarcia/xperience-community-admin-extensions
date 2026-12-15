namespace XperienceCommunity.AdminExtensions.Tests.ContentModel;

[TestClass]
public sealed class RestoreErrorFormatterTests
{
    // Shortened from the real error of a text-to-integer change with the value 'abc' (E-21).
    private const string REAL_ERROR =
        "Message: Restoration of object type \"Content type\" failed during objects' insertion and update. See inner exception for further details. " +
        "Exception type: CMS.ContinuousIntegration.ObjectTypeSerializationException Stack trace: at CMS.ContinuousIntegration.Internal.FileSystemRestoreJobBase.TryRun(...) " +
        "Message: Restoration of object type \"Content type\" (cms.contenttype) failed for object \"QA Types\" (ClassID: 5705). See inner exception for further details. " +
        "Exception type: CMS.ContinuousIntegration.ObjectTypeSerializationException Stack trace: at CMS.ContinuousIntegration.Internal.FileSystemChangedObjectsByTypeJobBase.ProcessChangedObject(...) " +
        "Message: [DataConnection.HandleError]: Query: ALTER TABLE [QA_Types] ALTER COLUMN [QATypesText] int NULL Caused exception: Conversion failed when converting the nvarchar value 'abc' to data type int. The statement has been terminated. " +
        "Exception type: System.Exception Stack trace: at CMS.DataEngine.AbstractDataConnection.HandleError(...) " +
        "Message: Conversion failed when converting the nvarchar value 'abc' to data type int. The statement has been terminated. " +
        "Exception type: Microsoft.Data.SqlClient.SqlException Stack trace: at Microsoft.Data.SqlClient.SqlConnection.OnError(...)";

    [TestMethod]
    public void Summarize_NamesTheObjectAndTheRootCause()
    {
        string summary = RestoreErrorFormatter.Summarize(REAL_ERROR);

        Assert.AreEqual(
            "'QA Types' couldn't be imported: Conversion failed when converting the nvarchar value 'abc' to data type int. " +
            "Nothing was changed for it. The full error is in the Event log.",
            summary);
    }

    [TestMethod]
    public void Summarize_UsesTheCausedExceptionOfALastQueryError()
    {
        string summary = RestoreErrorFormatter.Summarize(
            "Message: Query: ALTER TABLE [X] Caused exception: String or binary data would be truncated. Exception type: System.Exception Stack trace: at Y");

        StringAssert.StartsWith(summary, "An object of the package couldn't be imported: String or binary data would be truncated.");
    }

    [TestMethod]
    public void Summarize_KeepsPlainMessages()
    {
        Assert.AreEqual("Something went wrong.", RestoreErrorFormatter.Summarize("Something went wrong."));
    }

    [TestMethod]
    public void Summarize_ShortensVeryLongMessages()
    {
        Assert.AreEqual(600, RestoreErrorFormatter.Summarize(new string((char)120, 5000)).Length);
    }
}
