using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using ProMapCargo.Api.Services.Mail;

namespace ProMapCargo.Tests;

public class MailcowClientTests
{
    private sealed class FakeHandler(string response) : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }
        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request;
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(response, Encoding.UTF8, "application/json") };
        }
    }

    private static MailcowClient Client(FakeHandler handler)
        => new(new HttpClient(handler), Microsoft.Extensions.Options.Options.Create(new MailOptions
        {
            Mailcow = new MailcowOptions { BaseUrl = "https://mail.rajcicrados.rs", ApiKey = "KEY-123" }
        }));

    [Fact]
    public async Task Mailcow_AddMailbox_SendsKeyAndBody()
    {
        var handler = new FakeHandler("""[{"type":"success","msg":["mailbox_added","ana.petrovic.promapcargo@rajcicrados.rs"]}]""");

        await Client(handler).AddMailboxAsync("ana.petrovic.promapcargo", "Ana Petrović", "Pa55word-xyz", 1024, CancellationToken.None);

        Assert.Equal(HttpMethod.Post, handler.Request!.Method);
        Assert.Equal("https://mail.rajcicrados.rs/api/v1/add/mailbox", handler.Request.RequestUri!.ToString());
        Assert.Equal("KEY-123", handler.Request.Headers.GetValues("X-API-Key").Single());
        using var json = JsonDocument.Parse(handler.Body!);
        var root = json.RootElement;
        Assert.Equal("ana.petrovic.promapcargo", root.GetProperty("local_part").GetString());
        Assert.Equal("rajcicrados.rs", root.GetProperty("domain").GetString());
        Assert.Equal("Ana Petrović", root.GetProperty("name").GetString());
        Assert.Equal("Pa55word-xyz", root.GetProperty("password").GetString());
        Assert.Equal("Pa55word-xyz", root.GetProperty("password2").GetString());
        Assert.Equal("1024", root.GetProperty("quota").GetString());
        Assert.Equal("1", root.GetProperty("active").GetString());
    }

    [Fact]
    public async Task Mailcow_DangerResponse_Throws()
    {
        var handler = new FakeHandler("""[{"type":"danger","msg":["object_exists","ana@rajcicrados.rs"]}]""");

        var error = await Assert.ThrowsAsync<MailcowException>(
            () => Client(handler).AddMailboxAsync("ana", "Ana", "Pa55word-xyz", 1024, CancellationToken.None));
        Assert.Contains("object_exists", error.Message);
    }

    [Fact]
    public async Task Mailcow_SetActive_EditsMailbox()
    {
        var handler = new FakeHandler("""[{"type":"success","msg":["mailbox_modified","ana@rajcicrados.rs"]}]""");

        await Client(handler).SetActiveAsync("ana@rajcicrados.rs", false, CancellationToken.None);

        Assert.Equal("https://mail.rajcicrados.rs/api/v1/edit/mailbox", handler.Request!.RequestUri!.ToString());
        using var json = JsonDocument.Parse(handler.Body!);
        Assert.Equal("ana@rajcicrados.rs", json.RootElement.GetProperty("items")[0].GetString());
        Assert.Equal("0", json.RootElement.GetProperty("attr").GetProperty("active").GetString());
    }

    [Theory]
    [InlineData("{}", false)]
    [InlineData("""{"username":"ana@rajcicrados.rs","active":1}""", true)]
    public async Task Mailcow_MailboxExists(string response, bool expected)
    {
        var handler = new FakeHandler(response);

        Assert.Equal(expected, await Client(handler).MailboxExistsAsync("ana@rajcicrados.rs", CancellationToken.None));
        Assert.Equal("https://mail.rajcicrados.rs/api/v1/get/mailbox/ana%40rajcicrados.rs", handler.Request!.RequestUri!.AbsoluteUri);
    }
}
