using CalendarOverlay.Calendar;

namespace CalendarOverlay.Tests;

/// <summary>The setup guide's check of the client file the user picked. Values are placeholders.</summary>
public class CredentialsFileTests
{
    [Fact]
    public void Desktop_app_client_is_accepted()
    {
        const string json = """
            { "installed": { "client_id": "123-abc.apps.googleusercontent.com", "client_secret": "secret",
              "auth_uri": "https://accounts.google.com/o/oauth2/auth", "redirect_uris": ["http://localhost"] } }
            """;
        Assert.Null(CredentialsFile.Problem(json));
    }

    [Fact]
    public void Web_client_is_rejected_with_a_hint()
    {
        var problem = CredentialsFile.Problem("""{ "web": { "client_id": "x", "client_secret": "y" } }""");
        Assert.Contains("Desktop app", problem);
    }

    [Fact]
    public void Service_account_key_is_rejected()
    {
        var problem = CredentialsFile.Problem("""{ "type": "service_account", "client_email": "x" }""");
        Assert.Contains("service account", problem);
    }

    [Theory]
    [InlineData("""{ "installed": { "client_id": "x" } }""")]
    [InlineData("""{ "installed": { "client_id": "", "client_secret": "y" } }""")]
    [InlineData("""{ "installed": { "client_id": 5, "client_secret": "y" } }""")]
    public void Missing_id_or_secret_is_rejected(string json) =>
        Assert.Contains("missing", CredentialsFile.Problem(json));

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{ "installed": "x" }""")]
    public void Other_files_are_rejected(string json) =>
        Assert.NotNull(CredentialsFile.Problem(json));

    [Fact]
    public void Client_id_tells_clients_apart()
    {
        // Replacing the file with a different client clears the sign-in made with the old one.
        Assert.Equal("123-abc", CredentialsFile.ClientId("""{ "installed": { "client_id": "123-abc", "client_secret": "s" } }"""));
        Assert.Null(CredentialsFile.ClientId("""{ "web": { "client_id": "123-abc" } }"""));
        Assert.Null(CredentialsFile.ClientId("not json"));
        Assert.Null(CredentialsFile.ClientId("[]"));
    }
}
