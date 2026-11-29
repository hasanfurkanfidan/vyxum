using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using Shouldly;
using Xunit;

namespace Vyxum.Platform.Tests.Support;

public class SupportRedactorTests
{
    [Theory]
    [InlineData("Password")]
    [InlineData("password")]
    [InlineData("SmtpPassword")]
    [InlineData("Pwd")]
    [InlineData("passwd")]
    [InlineData("ClientSecret")]
    [InlineData("Key")]
    [InlineData("ApiKey")]
    [InlineData("api-key")]
    [InlineData("AccessToken")]
    [InlineData("Credentials")]
    [InlineData("WebhookSecret")]
    public void Names_of_secrets_are_recognised(string name)
    {
        SupportRedactor.IsSensitiveName(name).ShouldBeTrue();
    }

    [Theory]
    [InlineData("Provider")]
    [InlineData("DataDirectory")]
    [InlineData("NightlyTime")]
    [InlineData("Host")]
    [InlineData("")]
    [InlineData(null)]
    public void Ordinary_names_are_left_alone(string? name)
    {
        SupportRedactor.IsSensitiveName(name).ShouldBeFalse();
    }

    [Theory]
    [InlineData("Server=db;Database=Vyxum;User Id=vyxum;Password=s3cret!;TrustServerCertificate=True",
        "Server=db;Database=Vyxum;User Id=vyxum;Password=***;TrustServerCertificate=True")]
    [InlineData("Server=db;Pwd=abc;Database=x", "Server=db;Pwd=***;Database=x")]
    [InlineData("server=db; password = abc def ;database=x", "server=db; password = ***;database=x")]
    [InlineData("Server=db;Password=\"a;b\";Database=x", "Server=db;Password=***;Database=x")]
    [InlineData("Server=db;Password='a;b';Database=x", "Server=db;Password=***;Database=x")]
    [InlineData("Data Source=x;PASSWORD=Zz9", "Data Source=x;PASSWORD=***")]
    [InlineData("smtp://mail.example.com", "smtp://mail.example.com")]
    [InlineData("https://user:hunter2@erp.example.com/api", "https://user:***@erp.example.com/api")]
    [InlineData("Data Source=C:\\ProgramData\\Vyxum\\vyxum.db", "Data Source=C:\\ProgramData\\Vyxum\\vyxum.db")]
    [InlineData("see Token=abc123 in the log", "see Token=***")]
    [InlineData("{ \"apiKey\": \"abc\", \"host\": \"x\" }", "{ \"apiKey\": \"***\", \"host\": \"x\" }")]
    public void Secrets_inside_text_are_masked(string text, string expected)
    {
        SupportRedactor.RedactText(text).ShouldBe(expected);
    }

    [Fact]
    public void Text_without_secrets_is_unchanged()
    {
        const string text = "2026-11-29 12:00:00Z WARNING Vyxum.Platform: Backed up the database to /data/backups/x.db (reason nightly, 10 bytes).";
        SupportRedactor.RedactText(text).ShouldBe(text);
        SupportRedactor.RedactText("").ShouldBe("");
        SupportRedactor.RedactText(null).ShouldBe("");
    }

    [Fact]
    public void A_json_document_is_masked_by_key_name_at_any_depth_and_inside_embedded_connection_strings()
    {
        const string json = """
            {
              // comment
              "Vyxum": {
                "Database": { "Provider": "SqlServer", "ConnectionString": "Server=s;Database=d;User Id=u;Password=P@ss;" },
                "Agents": { "Key": "agent-key-123" },
                "Reports": { "Smtp": { "Host": "mail", "Password": "smtp-pass", "Port": 587 } },
                "Integration": { "Erp": { "Credentials": { "User": "u", "Secret": "s" }, "Tokens": ["t1", "t2"] } },
                "Webhook": { "Url": "https://hook.example.com/x", "SigningSecret": "whsec" },
                "Pin": { "ApiKey": 12345 }
              }
            }
            """;

        var result = SupportRedactor.RedactJson(json);

        foreach (var secret in new[] { "P@ss", "agent-key-123", "smtp-pass", "whsec", "t1", "t2", "12345" })
        {
            result.ShouldNotContain(secret);
        }

        result.ShouldContain("Server=s;Database=d;User Id=u;Password=***;");
        result.ShouldContain("\"Host\": \"mail\"");
        result.ShouldContain("\"Port\": 587");
        result.ShouldContain("https://hook.example.com/x");
        result.ShouldContain("\"Provider\": \"SqlServer\"");
        var parsed = JsonNode.Parse(result)!;
        parsed["Vyxum"]!["Agents"]!["Key"]!.GetValue<string>().ShouldBe("***");
        parsed["Vyxum"]!["Integration"]!["Erp"]!["Tokens"]!.ToJsonString().ShouldBe("[\"***\",\"***\"]");
    }

    [Fact]
    public void A_json_file_that_cannot_be_parsed_is_still_masked_as_text()
    {
        var result = SupportRedactor.RedactJson("{ \"Vyxum\": { \"Agents\": { \"Key\": \"abc\" }, broken Password=zzz;");

        result.ShouldNotContain("abc");
        result.ShouldNotContain("zzz");
    }

    [Fact]
    public void The_effective_configuration_shows_only_the_known_sections_and_masks_secrets()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Vyxum:Database:Provider"] = "SqlServer",
            ["Vyxum:Database:ConnectionString"] = "Server=a;Database=b;Password=pw1",
            ["Vyxum:Agents:Key"] = "agentsecret",
            ["Vyxum:Backup:KeepCount"] = "14",
            ["Vyxum:Hosts:0"] = "a",
            ["Vyxum:Hosts:1"] = "b",
            ["ConnectionStrings:Default"] = "Server=a;Pwd=pw2",
            ["PATH"] = "/usr/bin:/secret/path",
            ["MY_SECRET_ENV"] = "envsecret",
        }).Build();

        var result = SupportRedactor.RedactConfiguration(configuration).ToJsonString();

        result.ShouldNotContain("pw1");
        result.ShouldNotContain("pw2");
        result.ShouldNotContain("agentsecret");
        result.ShouldNotContain("envsecret");
        result.ShouldNotContain("/usr/bin");
        result.ShouldContain("\"Provider\":\"SqlServer\"");
        result.ShouldContain("\"KeepCount\":\"14\"");
        result.ShouldContain("\"Hosts\":[\"a\",\"b\"]");
    }
}
