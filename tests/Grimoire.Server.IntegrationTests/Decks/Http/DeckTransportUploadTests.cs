using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Grimoire.Server.Features.Decks.Internal.Http;
using Grimoire.Server.Features.Decks.Internal.Import.Preview;
using Grimoire.Server.Http;
using static Grimoire.Server.IntegrationTests.Decks.Http.DeckRequests;

namespace Grimoire.Server.IntegrationTests.Decks.Http;

/// <summary>
/// <c>POST /app-api/decks/{id}/import/preview-file</c>: one <c>mode</c> field and exactly one
/// <c>file</c> part with an accepted extension in any case. The file's raw bytes go to the
/// service, which answers encoding and size inside the preview.
/// </summary>
public sealed class DeckTransportUploadTests
{
    private static readonly byte[] DeckList = Encoding.UTF8.GetBytes("4 Llanowar Elves\n2 Forest");

    [Theory]
    [InlineData("deck.txt")]
    [InlineData("DECK.TXT")]
    [InlineData("list.Dec")]
    [InlineData("elves.DECK")]
    [InlineData("my elves.list")]
    [InlineData("export.v2.LiSt")]
    [InlineData("Élfes.txt")]
    public async Task AnAcceptedExtensionInAnyCaseIsPreviewed(string fileName)
    {
        using var host = DeckTransportTestHost.Create();
        var seed = Seed(host);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, TestContext.Current.CancellationToken);

        using var response = await SendAsync(browser, HttpMethod.Post, PathOf(seed), Upload("replace_all", (fileName, DeckList)));

        using var body = await OkAsync(response);
        Assert.Equal("replace_all", body.RootElement.GetProperty("mode").GetString());
        Assert.Equal("4 Llanowar Elves\n2 Forest", body.RootElement.GetProperty("sourceText").GetString());
        Assert.True(body.RootElement.GetProperty("complete").GetBoolean());
        var call = Assert.Single(host.Services.Calls);
        Assert.Equal("preview", call.Operation);
        Assert.Equal(DeckTransportTestHost.OwnerId, call.OwnerId);
        var preview = (InMemoryDeckServices.PreviewCall)call.Request!;
        Assert.Equal(DeckImportSource.File, preview.SourceKind);
        Assert.Equal(DeckImportMode.ReplaceAll, preview.Mode);
        Assert.Equal(DeckList, preview.Source);
    }

    /// <summary>A wrong extension, no extension, a dot-file named <c>.txt</c>, or an extension after a path separator.</summary>
    [Theory]
    [InlineData("deck.csv")]
    [InlineData("deck.txt.exe")]
    [InlineData("deck")]
    [InlineData("README")]
    [InlineData(".txt")]
    [InlineData("deck.")]
    [InlineData("deck.text")]
    public async Task AnUnsupportedFileNameIsTheFileValidationProblem(string fileName)
    {
        using var host = DeckTransportTestHost.Create();
        var seed = Seed(host);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, TestContext.Current.CancellationToken);

        using var response = await SendAsync(browser, HttpMethod.Post, PathOf(seed), Upload("merge_add", (fileName, DeckList)));

        var errors = await ValidationAsync(response, "file");
        Assert.Equal([DeckFailureText.UnsupportedFile], Messages(errors, "file"));
        Assert.Empty(host.Services.Calls);
    }

    [Fact]
    public async Task ZeroFilesIsTheChooseAFileProblem()
    {
        using var host = DeckTransportTestHost.Create();
        var seed = Seed(host);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, TestContext.Current.CancellationToken);

        using (var none = await SendAsync(browser, HttpMethod.Post, PathOf(seed), Upload("merge_add")))
        {
            var errors = await ValidationAsync(none, "file");
            Assert.Equal([DeckFailureText.NoFile], Messages(errors, "file"));
        }

        // A browser sends a file part with an empty file name when no file was chosen.
        var empty = Upload("merge_add");
        var part = new ByteArrayContent([]);
        part.Headers.ContentDisposition = ContentDispositionHeaderValue.Parse("form-data; name=\"file\"; filename=\"\"");
        part.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        empty.Add(part);
        using var unchosen = await SendAsync(browser, HttpMethod.Post, PathOf(seed), empty);
        var unchosenErrors = await ValidationAsync(unchosen, "file");
        Assert.Equal([DeckFailureText.NoFile], Messages(unchosenErrors, "file"));
        Assert.Empty(host.Services.Calls);
    }

    [Fact]
    public async Task TwoFilesIsTheOneFileAtATimeProblem()
    {
        using var host = DeckTransportTestHost.Create();
        var seed = Seed(host);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, TestContext.Current.CancellationToken);

        using var response = await SendAsync(
            browser,
            HttpMethod.Post,
            PathOf(seed),
            Upload("merge_add", ("deck.txt", DeckList), ("side.txt", DeckList)));

        var errors = await ValidationAsync(response, "file");
        Assert.Equal([DeckFailureText.TooManyFiles], Messages(errors, "file"));
        Assert.Empty(host.Services.Calls);
    }

    /// <summary>The mode is exactly one of the three tokens, sent once; the file is still judged.</summary>
    /// <param name="modes">The <c>mode</c> fields sent, separated by <c>|</c>.</param>
    [Theory]
    [InlineData("")]
    [InlineData("MERGE_ADD")]
    [InlineData("merge_add ")]
    [InlineData("merge_add|merge_add")]
    public async Task AnAbsentRepeatedOrUnknownModeIsTheModeProblem(string modes)
    {
        using var host = DeckTransportTestHost.Create();
        var seed = Seed(host);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, TestContext.Current.CancellationToken);
        var form = Upload(null, ("deck.csv", DeckList));
        foreach (var mode in modes.Split('|', StringSplitOptions.RemoveEmptyEntries))
        {
            form.Add(new StringContent(mode), "mode");
        }

        using var response = await SendAsync(browser, HttpMethod.Post, PathOf(seed), form);

        var errors = await ValidationAsync(response, "file", "mode");
        Assert.Equal([DeckFailureText.InvalidMode], Messages(errors, "mode"));
        Assert.Equal([DeckFailureText.UnsupportedFile], Messages(errors, "file"));
        Assert.Empty(host.Services.Calls);
    }

    [Theory]
    [InlineData("application/json", """{"mode":"merge_add","file":"4 Forest"}""")]
    [InlineData("multipart/form-data", "--x\r\n")]
    [InlineData("multipart/form-data; boundary=x", "not multipart at all")]
    [InlineData("text/plain", "4 Forest")]
    public async Task ABodyThatIsNotWellFormedMultipartHasNoModeAndNoFile(string mediaType, string body)
    {
        using var host = DeckTransportTestHost.Create();
        var seed = Seed(host);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, TestContext.Current.CancellationToken);
        var content = new StringContent(body, Encoding.UTF8);
        content.Headers.ContentType = MediaTypeHeaderValue.Parse(mediaType);

        using var response = await SendAsync(browser, HttpMethod.Post, PathOf(seed), content);

        var errors = await ValidationAsync(response, "file", "mode");
        Assert.Equal([DeckFailureText.NoFile], Messages(errors, "file"));
        Assert.Empty(host.Services.Calls);
    }

    /// <summary>Bytes that are not UTF-8 reach the parser unchanged, and the preview carries a null source text.</summary>
    [Fact]
    public async Task InvalidUtf8IsAPreviewWithANullSourceText()
    {
        using var host = DeckTransportTestHost.Create();
        var seed = Seed(host);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, TestContext.Current.CancellationToken);
        byte[] latin1 = [.. "4 Llanowar Elves\n1 "u8, 0xC9, .. "lfe\n"u8];

        using var response = await SendAsync(browser, HttpMethod.Post, PathOf(seed), Upload("merge_add", ("deck.dec", latin1)));

        using var body = await OkAsync(response);
        Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("sourceText").ValueKind);
        Assert.Equal(64, body.RootElement.GetProperty("sourceHash").GetString()!.Length);
        Assert.False(body.RootElement.GetProperty("complete").GetBoolean());
        Assert.Empty(body.RootElement.GetProperty("rows").EnumerateArray());
        var issue = Assert.Single(body.RootElement.GetProperty("issues").EnumerateArray());
        Assert.Equal("invalid_encoding", issue.GetProperty("code").GetString());
        Assert.Equal(latin1, ((InMemoryDeckServices.PreviewCall)host.Services.Calls[^1].Request!).Source);
    }

    /// <summary>A file over the parser's 128,000 bytes but within 512 KiB is the parser's preview, not a <c>413</c>.</summary>
    [Fact]
    public async Task AFileOverTheParserLimitIsAnInputTooLargePreview()
    {
        using var host = DeckTransportTestHost.Create();
        var seed = Seed(host);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, TestContext.Current.CancellationToken);
        var large = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("1 Forest\n", 200_000 / 9 + 1)));
        Assert.InRange(large.Length, 200_000, MaxBodyBytes - 1_024);

        using var response = await SendAsync(browser, HttpMethod.Post, PathOf(seed), Upload("merge_add", ("big.txt", large)));

        using var body = await OkAsync(response);
        Assert.False(body.RootElement.GetProperty("complete").GetBoolean());
        Assert.Equal(
            "input_too_large",
            Assert.Single(body.RootElement.GetProperty("issues").EnumerateArray()).GetProperty("code").GetString());
        Assert.Equal(large, ((InMemoryDeckServices.PreviewCall)host.Services.Calls[^1].Request!).Source);
    }

    [Fact]
    public async Task AnUploadOver512KiBAnswers413()
    {
        using var host = DeckTransportTestHost.Create();
        var seed = Seed(host);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, TestContext.Current.CancellationToken);

        using var response = await SendAsync(
            browser,
            HttpMethod.Post,
            PathOf(seed),
            Upload("merge_add", ("big.txt", new byte[MaxBodyBytes])));

        using var _ = await ProblemAsync(response, HttpStatusCode.RequestEntityTooLarge, ProblemTypes.PayloadTooLarge);
        Assert.Empty(host.Services.Calls);
    }

    /// <summary>The RFC 5987 <c>filename*</c> wins over <c>filename</c>, as browsers mean it to.</summary>
    [Fact]
    public async Task TheExtendedFileNameDecides()
    {
        using var host = DeckTransportTestHost.Create();
        var seed = Seed(host);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, TestContext.Current.CancellationToken);

        async Task<HttpResponseMessage> SendAsync(string disposition)
        {
            var form = Upload("merge_add");
            var part = new ByteArrayContent(DeckList);
            part.Headers.ContentDisposition = ContentDispositionHeaderValue.Parse(disposition);
            form.Add(part);
            return await DeckRequests.SendAsync(browser, HttpMethod.Post, PathOf(seed), form);
        }

        using (var accepted = await SendAsync("form-data; name=\"file\"; filename=\"deck.csv\"; filename*=UTF-8''%C3%A9lfes.deck"))
        {
            using var _ = await OkAsync(accepted);
        }

        using var refused = await SendAsync("form-data; name=\"file\"; filename=\"deck.txt\"; filename*=UTF-8''deck.csv");
        await ValidationAsync(refused, "file");
    }

    /// <summary>
    /// The SPA sends the antiforgery token as a header; a token sent as a form field instead
    /// makes request protection read the form first, and the upload is read from that form.
    /// </summary>
    [Fact]
    public async Task AnAntiforgeryTokenInTheFormStillReadsTheUpload()
    {
        using var host = DeckTransportTestHost.Create();
        var seed = Seed(host);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, TestContext.Current.CancellationToken);
        var form = Upload("merge_add", ("deck.list", DeckList));
        form.Add(new StringContent(browser.AntiforgeryToken!), AppApiRequestProtection.AntiforgeryFormField);

        using var response = await DeckRequests.SendAsync(browser, HttpMethod.Post, PathOf(seed), form, antiforgery: false);

        using var body = await OkAsync(response);
        Assert.Equal(DeckList, ((InMemoryDeckServices.PreviewCall)Assert.Single(host.Services.Calls).Request!).Source);
    }

    private static string PathOf(DeckSeed seed) => $"{Prefix}/{seed.DeckId:D}/import/preview-file";
}
