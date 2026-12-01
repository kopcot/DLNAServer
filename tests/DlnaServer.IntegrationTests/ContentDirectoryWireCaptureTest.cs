using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DlnaServer.Core.Contracts;
using DlnaServer.Core.Contracts.Processing;
using DlnaServer.Core.Dlna;
using DlnaServer.Core.Hosting;
using DlnaServer.Host;
using DlnaServer.Host.Upnp.Control;
using DlnaServer.Persistence.Repositories;
using DlnaServer.Upnp.Constants;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static DlnaServer.IntegrationTests.BrowseSoapBodies;

namespace DlnaServer.IntegrationTests
{
    /// <summary>
    /// What a television receives from the ContentDirectory control URL - status line, every header in order and
    /// the body - captured over a raw socket from the real Host, for Browse and for the requests around it.
    /// </summary>
    /// <remarks>
    /// The captures under <c>WireCaptures/ContentDirectory</c> were recorded at <c>6c71193</c>, while every SOAP
    /// action was still answered by SoapCore, so they pin the bytes a Browse answered outside it must reproduce.
    /// They are this server's own output, not the reference server's - those are <c>GoldenFiles/</c>. Regenerate
    /// one only for a deliberate wire change, and say so in the change.
    /// <para>
    /// Masked: the <c>Date</c> header, identifiers, dates, the endpoint in URLs and the temporary folder's name;
    /// <c>Content-Length</c> is masked only after it is checked against the body actually received, and against the
    /// capture's body unmasked with this run's values. The envelope is indented with the platform's newline, so the
    /// capture holds LF and is compared in the platform's form; the DIDL inside <c>Result</c> must hold no line break.
    /// </para>
    /// <para>
    /// The Host is started once for the fixture and advertises over SSDP while it runs, as
    /// <see cref="RestartReleasesHostTest"/>'s does; it shares the data-protection key ring in the user's profile.
    /// </para>
    /// <para>
    /// Run twice: with <c>Dlna.Compatibility.AnswerBrowseOutsideSoapCore</c> on, and off, when SoapCore answers every
    /// request - and both runs must produce the same captures.
    /// </para>
    /// </remarks>
    [TestFixture(true)]
    [TestFixture(false)]
    [NonParallelizable]
    internal sealed class ContentDirectoryWireCaptureTest
    {
        private const string QuotedBrowseAction = "\"urn:schemas-upnp-org:service:ContentDirectory:1#Browse\"";
        private const string Utf8ContentType = "text/xml; charset=\"utf-8\"";
        private const int SubtitledFilmCount = 40;
        private const int PlainClipCount = 40;
        private const int LargeEnvelopeThreshold = 65_536;
        // Long enough that a 32-film page passes 65,536 bytes on Linux too, whose URLs and line breaks are shorter.
        private const string FilmTitle = "A Rather Long Title & Its Subtitles, the Extended Cut, Remastered with Commentary and Extras, "
            + "Restored from the Original Negative";

        private static readonly TimeSpan StartupTimeout = TimeSpan.FromSeconds(60);
        private static readonly string[] SubtitleLanguages = ["en", "cs", "de", "fr"];

        // The requests the Browse middleware must leave to SoapCore; it answers every other one itself.
        private static readonly HashSet<string> AnsweredBySoapCore = new(StringComparer.Ordinal)
        {
            "browse-without-sort-criteria",
            "fault-non-integer-starting-index",
            "fault-malformed-xml",
            "fault-unknown-action",
            "get-system-update-id",
        };

        private readonly RecordingLoggerProvider _logs = new();
        private readonly bool _answerBrowseOutsideSoapCore;

        private string _root = null!;
        private WebApplication _app = null!;
        private int _mediaPort;
        private Dictionary<string, string> _placeholders = null!;
        private Serilog.ILogger _previousLogger = null!;
        private string _previousDirectory = null!;
        private (string Name, string? Value)[] _previousVariables = null!;

        public ContentDirectoryWireCaptureTest(bool answerBrowseOutsideSoapCore)
        {
            _answerBrowseOutsideSoapCore = answerBrowseOutsideSoapCore;
        }

        private static IEnumerable<TestCaseData> Cases
        {
            get
            {
                yield return Case("browse-root", QuotedBrowseAction, Utf8ContentType, Browse("0", "BrowseDirectChildren", "*", "0", "0", ""));
                yield return Case(
                    "browse-folder-subtitled-page",
                    QuotedBrowseAction,
                    Utf8ContentType,
                    Browse("{media}", "BrowseDirectChildren", "*", "0", "32", ""));
                yield return Case(
                    "browse-folder-second-page",
                    QuotedBrowseAction,
                    Utf8ContentType,
                    Browse("{media}", "BrowseDirectChildren", "*", "32", "32", ""));
                yield return Case(
                    "browse-folder-plain-page",
                    QuotedBrowseAction,
                    Utf8ContentType,
                    Browse("{plain}", "BrowseDirectChildren", "*", "0", "32", ""));
                yield return Case(
                    "browse-metadata-of-a-film",
                    QuotedBrowseAction,
                    Utf8ContentType,
                    Browse("{film}", "BrowseMetadata", "*", "0", "0", ""));
                yield return Case(
                    "browse-narrow-filter",
                    QuotedBrowseAction,
                    Utf8ContentType,
                    Browse("{media}", "BrowseDirectChildren", "dc:title,upnp:class", "0", "3", "-dc:title"));
                yield return Case(
                    "browse-unquoted-soapaction",
                    "urn:schemas-upnp-org:service:ContentDirectory:1#Browse",
                    Utf8ContentType,
                    Browse("{plain}", "BrowseDirectChildren", "*", "0", "2", ""));
                yield return Case(
                    "browse-plain-content-type",
                    QuotedBrowseAction,
                    "text/xml",
                    Browse("{plain}", "BrowseDirectChildren", "*", "0", "2", ""));
                yield return Case(
                    "browse-reordered-with-an-unknown-element",
                    QuotedBrowseAction,
                    Utf8ContentType,
                    Envelope("<u:Browse xmlns:u=\"urn:schemas-upnp-org:service:ContentDirectory:1\">"
                        + "<RequestedCount>2</RequestedCount><Filter>*</Filter><Unknown>x</Unknown>"
                        + "<StartingIndex>1</StartingIndex><SortCriteria></SortCriteria>"
                        + "<BrowseFlag>BrowseDirectChildren</BrowseFlag><ObjectID>{plain}</ObjectID></u:Browse>"));
                yield return Case(
                    "browse-without-sort-criteria",
                    QuotedBrowseAction,
                    Utf8ContentType,
                    Envelope("<u:Browse xmlns:u=\"urn:schemas-upnp-org:service:ContentDirectory:1\">"
                        + "<ObjectID>{plain}</ObjectID><BrowseFlag>BrowseDirectChildren</BrowseFlag><Filter>*</Filter>"
                        + "<StartingIndex>0</StartingIndex><RequestedCount>2</RequestedCount></u:Browse>"));
                yield return Case(
                    "browse-empty-elements",
                    QuotedBrowseAction,
                    Utf8ContentType,
                    Envelope("<u:Browse xmlns:u=\"urn:schemas-upnp-org:service:ContentDirectory:1\">"
                        + "<ObjectID>{plain}</ObjectID><BrowseFlag>BrowseDirectChildren</BrowseFlag><Filter/>"
                        + "<StartingIndex>0</StartingIndex><RequestedCount>2</RequestedCount><SortCriteria/></u:Browse>"));
                yield return Case(
                    "browse-indented-request",
                    QuotedBrowseAction,
                    Utf8ContentType,
                    "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\" "
                        + "s:encodingStyle=\"http://schemas.xmlsoap.org/soap/encoding/\">\r\n  <s:Body>\r\n"
                        + "    <u:Browse xmlns:u=\"urn:schemas-upnp-org:service:ContentDirectory:1\">\r\n"
                        + "      <ObjectID>{plain}</ObjectID>\r\n      <BrowseFlag>BrowseDirectChildren</BrowseFlag>\r\n"
                        + "      <Filter>*</Filter>\r\n      <StartingIndex>3</StartingIndex>\r\n"
                        + "      <RequestedCount>2</RequestedCount>\r\n      <SortCriteria>+dc:title</SortCriteria>\r\n"
                        + "    </u:Browse>\r\n  </s:Body>\r\n</s:Envelope>\r\n");
                yield return Case(
                    "browse-unquoted-charset",
                    QuotedBrowseAction,
                    "text/xml; charset=utf-8",
                    Browse("{plain}", "BrowseDirectChildren", "*", "0", "2", ""));
                yield return Case(
                    "browse-negative-starting-index",
                    QuotedBrowseAction,
                    Utf8ContentType,
                    Browse("{plain}", "BrowseDirectChildren", "*", "-5", "2", ""));
                yield return Case(
                    "browse-unknown-object-id",
                    QuotedBrowseAction,
                    Utf8ContentType,
                    Browse("no-such-object", "BrowseDirectChildren", "*", "0", "2", ""));
                yield return Case(
                    "browse-metadata-of-the-root",
                    QuotedBrowseAction,
                    Utf8ContentType,
                    Browse("0", "BrowseMetadata", "*", "0", "0", ""));
                yield return Case(
                    "fault-non-integer-starting-index",
                    QuotedBrowseAction,
                    Utf8ContentType,
                    Browse("{plain}", "BrowseDirectChildren", "*", "abc", "2", ""));
                yield return Case(
                    "fault-malformed-xml",
                    QuotedBrowseAction,
                    Utf8ContentType,
                    "<?xml version=\"1.0\" encoding=\"utf-8\"?><s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\">"
                        + "<s:Body><u:Browse xmlns:u=\"urn:schemas-upnp-org:service:ContentDirectory:1\"><ObjectID>0</ObjectID>");
                yield return Case(
                    "fault-unknown-action",
                    "\"urn:schemas-upnp-org:service:ContentDirectory:1#NoSuchAction\"",
                    Utf8ContentType,
                    Envelope("<u:NoSuchAction xmlns:u=\"urn:schemas-upnp-org:service:ContentDirectory:1\"/>"));
                yield return Case(
                    "get-system-update-id",
                    "\"urn:schemas-upnp-org:service:ContentDirectory:1#GetSystemUpdateID\"",
                    Utf8ContentType,
                    Envelope("<u:GetSystemUpdateID xmlns:u=\"urn:schemas-upnp-org:service:ContentDirectory:1\"/>"));
            }
        }

        [OneTimeSetUp]
        public async Task OneTimeSetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "dlna-wire-" + Guid.NewGuid().ToString("N"));
            var media = Path.Combine(_root, "media");
            var plain = Path.Combine(media, "Plain");
            _ = Directory.CreateDirectory(plain);
            CreateLibrary(media: media, plain: plain);

            var arguments = WriteHostConfiguration(media);
            _previousLogger = Serilog.Log.Logger;
            _previousDirectory = Environment.CurrentDirectory;
            _previousVariables = OverrideEnvironment();

            // The Host's log sinks write relative to the working directory, as they do beside the binaries.
            Environment.CurrentDirectory = _root;

            _app = Program.BuildApplication(
                args: arguments,
                restartSignal: new RestartSignal(),
                databaseResetSignal: new DatabaseResetSignal());

            // Recorded so each capture also proves which side answered it: the middleware or SoapCore.
            _app.Services.GetRequiredService<ILoggerFactory>().AddProvider(_logs);

            await _app.StartAsync(CancellationToken.None);

            using var timeout = new CancellationTokenSource(StartupTimeout);
            await _app.Services.GetRequiredService<IDatabaseReadySignal>().WaitAsync(timeout.Token);
            _placeholders = await WaitForLibraryAsync(media: media, plain: plain, cancellationToken: timeout.Token);
            await DescribeFilmsAsync(media);
            await WaitForStableAnswerAsync(cancellationToken: timeout.Token);
        }

        [OneTimeTearDown]
        public async Task OneTimeTearDown()
        {
            try
            {
                await _app.StopAsync(CancellationToken.None);
                await _app.DisposeAsync();
            }
            finally
            {
                Environment.CurrentDirectory = _previousDirectory;
                Serilog.Log.Logger = _previousLogger;

                foreach (var (name, value) in _previousVariables)
                {
                    Environment.SetEnvironmentVariable(name, value);
                }

                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                Directory.Delete(_root, recursive: true);
            }
        }

        /// <summary>
        /// Every request to the ContentDirectory control URL is answered with the recorded bytes: same status, same
        /// headers in the same order, a Content-Length matching the body, and the same envelope.
        /// </summary>
        [TestCaseSource(nameof(Cases))]
        public async Task Post_ToTheContentDirectoryControlUrl_AnswersWithTheRecordedBytes(
            string name,
            string soapAction,
            string contentType,
            string body)
        {
            // Arrange
            var request = Fill(body);
            var answeredBefore = CountAnsweredOutsideSoapCore();

            // Act
            var response = await SendAsync(
                soapAction: soapAction,
                contentType: contentType,
                body: request,
                cancellationToken: CancellationToken.None);

            // Assert
            var (head, payload) = Split(response);
            ContentLength(head).Should().Be(payload.Length,
                "because the response is framed by a Content-Length matching its body, never chunked, as SoapCore frames it");
            head.Should().NotContain("Transfer-Encoding",
                "because a television reads the body by its Content-Length");

            var isAnsweredOutsideSoapCore = _answerBrowseOutsideSoapCore && !AnsweredBySoapCore.Contains(name);
            (CountAnsweredOutsideSoapCore() - answeredBefore).Should().Be(isAnsweredOutsideSoapCore ? 1 : 0,
                isAnsweredOutsideSoapCore
                    ? "because this Browse must be answered outside SoapCore, or the capture proves nothing about that path"
                    : _answerBrowseOutsideSoapCore
                        ? "because this request is one the Browse middleware must leave to SoapCore"
                        : "because with Dlna.Compatibility.AnswerBrowseOutsideSoapCore off SoapCore answers every request");

            ResultText(Encoding.UTF8.GetString(payload)).Should().NotContainAny(["\r", "\n"],
                "because the DIDL-Lite inside Result is one line, and the rendering below breaks it at each element");

            var actual = Render(head: head, payload: payload, tokens: out var tokens);
            var capturePath = Path.Combine(TestContext.CurrentContext.TestDirectory, "WireCaptures", "ContentDirectory", name + ".txt");

            if (!File.Exists(capturePath))
            {
                var recorded = Path.Combine(TestContext.CurrentContext.WorkDirectory, name + ".actual.txt");
                File.WriteAllText(recorded, actual);
                Assert.Fail($"No capture for {name}; this run's response is in {recorded}.");
            }

            var expected = File.ReadAllText(capturePath).Replace("\r\n", "\n", StringComparison.Ordinal);
            actual.Should().Be(expected,
                "because a television must receive exactly what SoapCore sent it before Browse was answered outside SoapCore");
            ContentLength(head).Should().Be(LengthOfCapturedBody(capture: expected, tokens: tokens),
                "because the Content-Length is the capture's own body in bytes, with this run's values and the platform's "
                + "newline - which the masked header cannot show");
        }

        /// <summary>
        /// The subtitled page is the one M-03 is about: its envelope is past 65,536 bytes, where a buffer doubling
        /// to hold it lands on the large object heap.
        /// </summary>
        [Test]
        public async Task Post_TheSubtitledFolderPage_IsLargerThanSixtyFourKilobytes()
        {
            // Arrange
            var request = Fill(Browse("{media}", "BrowseDirectChildren", "*", "0", "32", ""));

            // Act
            var response = await SendAsync(
                soapAction: QuotedBrowseAction,
                contentType: Utf8ContentType,
                body: request,
                cancellationToken: CancellationToken.None);

            // Assert
            Split(response).Payload.Length.Should().BeGreaterThan(LargeEnvelopeThreshold,
                "because the capture of this page must cover the envelope size that used to reach the large object heap");
        }

        private int CountAnsweredOutsideSoapCore()
        {
            return _logs.Entries.Count(static entry =>
                entry.Category == typeof(BrowseSoapMiddleware).FullName && entry.EventId.Id == 1);
        }

        private static TestCaseData Case(string name, string soapAction, string contentType, string body)
        {
            return new TestCaseData(name, soapAction, contentType, body).SetArgDisplayNames(name);
        }

        // A folder of films with four subtitles each - enough for a 32-item page to pass 65,536 bytes - and a
        // folder of plain clips. Every file gets its own date, so no two tie on Recently added.
        private static void CreateLibrary(string media, string plain)
        {
            var date = new DateTime(2026, 1, 1, 10, 0, 0, DateTimeKind.Utc);

            for (var index = 1; index <= SubtitledFilmCount; index++)
            {
                var film = FilmPath(media: media, index: index);
                CreateFile(path: film, date: date.AddHours(index));

                foreach (var language in SubtitleLanguages)
                {
                    CreateFile(path: Path.ChangeExtension(film, $".{language}.srt"), date: date.AddHours(index));
                }
            }

            for (var index = 1; index <= PlainClipCount; index++)
            {
                var clip = string.Create(CultureInfo.InvariantCulture, $"Clip {index:D2}.mkv");
                CreateFile(path: Path.Combine(plain, clip), date: date.AddDays(10).AddHours(index));
            }
        }

        private static string FilmPath(string media, int index)
        {
            return Path.Combine(media, string.Create(CultureInfo.InvariantCulture, $"Film {index:D2} - {FilmTitle}.mkv"));
        }

        private static void CreateFile(string path, DateTime date)
        {
            File.WriteAllBytes(path, new byte[16]);
            File.SetCreationTimeUtc(path, date);
            File.SetLastWriteTimeUtc(path, date);
        }

        // Probed metadata and a preview for every film, as a library ffmpeg has processed carries - written directly,
        // since no ffmpeg is present, and what makes a 32-film page as large as a real one.
        private async Task DescribeFilmsAsync(string media)
        {
            using var scope = _app.Services.CreateScope();
            var files = scope.ServiceProvider.GetRequiredService<IMediaFileRepository>();

            for (var index = 1; index <= SubtitledFilmCount; index++)
            {
                var film = (await files.GetByPathAsync(
                    fullPath: FilmPath(media: media, index: index),
                    cancellationToken: CancellationToken.None))!;
                await files.SaveMetadataAsync(
                    publicId: film.PublicId,
                    metadata: new MediaMetadataResult(
                        [
                            new AudioStreamDto
                            {
                                StreamIndex = 1,
                                Codec = "ac3",
                                Channels = 6,
                                SampleRate = 48_000,
                                IsDefault = true,
                                Duration = TimeSpan.FromMinutes(95),
                            },
                        ],
                        new VideoStreamDto { Width = 1920, Height = 1080, Bitrate = 8_000_000, Codec = "h264" },
                        []),
                    extractedFromContentStamp: film.ContentStamp,
                    cancellationToken: CancellationToken.None);
                await files.SaveThumbnailAsync(
                    publicId: film.PublicId,
                    thumbnail: new GeneratedThumbnail(
                        Path.Combine(media, ".@__thumb", Path.GetFileName(film.FullPath) + ".jpg"),
                        DlnaMime.ImageJpeg,
                        Width: 160,
                        Height: 90,
                        SizeInBytes: 1234,
                        Content: [1, 2, 3],
                        WasAdopted: false),
                    extractedFromContentStamp: film.ContentStamp,
                    cancellationToken: CancellationToken.None);
            }
        }

        // The background processing service may still be settling the clips; the captures are taken once two
        // answers a second apart agree.
        private async Task WaitForStableAnswerAsync(CancellationToken cancellationToken)
        {
            var previous = string.Empty;

            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var root = await SendAsync(
                    soapAction: QuotedBrowseAction,
                    contentType: Utf8ContentType,
                    body: Fill(Browse("0", "BrowseDirectChildren", "*", "0", "0", "")),
                    cancellationToken: CancellationToken.None);
                var folder = await SendAsync(
                    soapAction: QuotedBrowseAction,
                    contentType: Utf8ContentType,
                    body: Fill(Browse("{media}", "BrowseDirectChildren", "*", "0", "32", "")),
                    cancellationToken: CancellationToken.None);
                var current = Encoding.UTF8.GetString(Split(root).Payload) + Encoding.UTF8.GetString(Split(folder).Payload);

                if (string.Equals(current, previous, StringComparison.Ordinal))
                {
                    return;
                }

                previous = current;
                await Task.Delay(TimeSpan.FromSeconds(1), CancellationToken.None);
            }
        }

        // Waits until the first scan has indexed every file and linked every subtitle, then returns the identifiers
        // the requests address.
        private async Task<Dictionary<string, string>> WaitForLibraryAsync(
            string media,
            string plain,
            CancellationToken cancellationToken)
        {
            var lastFilm = FilmPath(media: media, index: SubtitledFilmCount);
            var lastClip = Path.Combine(plain, $"Clip {PlainClipCount:D2}.mkv");
            var state = "nothing indexed yet";

            while (true)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    throw new TimeoutException($"The library was not ready in time: {state}.");
                }

                using (var scope = _app.Services.CreateScope())
                {
                    var directories = scope.ServiceProvider.GetRequiredService<IMediaDirectoryRepository>();
                    var files = scope.ServiceProvider.GetRequiredService<IMediaFileRepository>();
                    var mediaRow = await directories.GetByPathAsync(fullPath: media, cancellationToken: CancellationToken.None);
                    var plainRow = await directories.GetByPathAsync(fullPath: plain, cancellationToken: CancellationToken.None);
                    var film = await files.GetByPathAsync(fullPath: lastFilm, cancellationToken: CancellationToken.None);
                    var clip = await files.GetByPathAsync(fullPath: lastClip, cancellationToken: CancellationToken.None);

                    if (mediaRow is not null && plainRow is not null && film is not null && clip is not null)
                    {
                        var placeholders = new Dictionary<string, string>(StringComparer.Ordinal)
                        {
                            ["{media}"] = mediaRow.PublicId.ToString(),
                            ["{plain}"] = plainRow.PublicId.ToString(),
                            ["{film}"] = film.PublicId.ToString(),
                        };
                        var metadata = await SendAsync(
                            soapAction: QuotedBrowseAction,
                            contentType: Utf8ContentType,
                            body: Browse(placeholders["{film}"], "BrowseMetadata", "*", "0", "0", ""),
                            cancellationToken: CancellationToken.None);
                        var captions = Regex.Matches(Encoding.UTF8.GetString(metadata), Regex.Escape("http-get:*:text/srt:")).Count;

                        if (captions == SubtitleLanguages.Length)
                        {
                            return placeholders;
                        }

                        state = $"{captions} subtitles linked to the last film";
                    }
                    else
                    {
                        state = $"media {mediaRow is not null}, Plain {plainRow is not null}, last film {film is not null}, "
                            + $"last clip {clip is not null}";
                    }
                }

                await Task.Delay(TimeSpan.FromMilliseconds(250), CancellationToken.None);
            }
        }

        private string Fill(string body)
        {
            foreach (var (placeholder, value) in _placeholders)
            {
                body = body.Replace(placeholder, value, StringComparison.Ordinal);
            }

            return body;
        }

        // HTTP/1.1 with no Connection header, as a television sends it, so the response is framed exactly as theirs
        // is. Reads the head, then exactly the body its framing announces.
        private async Task<byte[]> SendAsync(
            string soapAction,
            string contentType,
            string body,
            CancellationToken cancellationToken)
        {
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, _mediaPort, cancellationToken);
            var stream = client.GetStream();

            var content = Encoding.UTF8.GetBytes(body);
            var head = $"POST {UpnpServices.ControlPath.ContentDirectory} HTTP/1.1\r\n"
                + $"Host: 127.0.0.1:{_mediaPort}\r\n"
                + $"Content-Type: {contentType}\r\n"
                + $"SOAPAction: {soapAction}\r\n"
                + $"Content-Length: {content.Length}\r\n"
                + "\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(head), cancellationToken);
            await stream.WriteAsync(content, cancellationToken);

            var received = new MemoryStream();
            var buffer = new byte[8192];
            var headLength = -1;

            while (headLength < 0)
            {
                var read = await stream.ReadAsync(buffer, cancellationToken);

                if (read == 0)
                {
                    throw new IOException("The server closed the connection before the response head ended.");
                }

                received.Write(buffer, 0, read);
                headLength = IndexOf(received.ToArray(), "\r\n\r\n"u8) + 4;
                headLength = headLength < 4 ? -1 : headLength;
            }

            var responseHead = Encoding.ASCII.GetString(received.ToArray(), 0, headLength);
            var total = headLength + ContentLength(responseHead);

            while (received.Length < total)
            {
                var read = await stream.ReadAsync(buffer, cancellationToken);

                if (read == 0)
                {
                    throw new IOException("The server closed the connection before the announced body ended.");
                }

                received.Write(buffer, 0, read);
            }

            return received.ToArray();
        }

        private static int IndexOf(byte[] haystack, ReadOnlySpan<byte> needle)
        {
            return haystack.AsSpan().IndexOf(needle);
        }

        private static (string Head, byte[] Payload) Split(byte[] response)
        {
            var headLength = IndexOf(response, "\r\n\r\n"u8) + 4;

            return (Encoding.ASCII.GetString(response, 0, headLength), response[headLength..]);
        }

        private static int ContentLength(string head)
        {
            var match = Regex.Match(head, "\r\nContent-Length: (\\d+)\r\n");
            match.Success.Should().BeTrue(
                "because every response from the control URL carries a Content-Length");

            return int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        }

        // One header per line and the envelope's own lines in LF, with the escaped DIDL broken at each element so a
        // failure points at the element. Nothing the masks below leave alone is altered; tokens maps each mask back
        // to the value it stands for in this response.
        private string Render(string head, byte[] payload, out Dictionary<string, string> tokens)
        {
            var body = Encoding.UTF8.GetString(payload);
            body.Replace(Environment.NewLine, string.Empty, StringComparison.Ordinal).Should().NotContainAny(["\r", "\n"],
                "because the envelope's line breaks are the platform's newline and nothing else");
            body = body.Replace(Environment.NewLine, "\n", StringComparison.Ordinal);

            var text = head.Replace("\r\n", "\n", StringComparison.Ordinal) + body.Replace("&gt;&lt;", "&gt;\n&lt;", StringComparison.Ordinal);
            text = Regex.Replace(text, "\nDate: [^\n]+\n", "\nDate: {date}\n");
            text = Regex.Replace(text, "\nContent-Length: \\d+\n", "\nContent-Length: {length}\n");

            tokens = new Dictionary<string, string>(StringComparer.Ordinal);

            return MaskVolatile(text, tokens);
        }

        /// <remarks>
        /// The same tokens as <see cref="ContentDirectoryBrowseTest"/>: each identifier and date is numbered in the
        /// order it first appears, so a value that moved from one element to another still fails the comparison.
        /// </remarks>
        private string MaskVolatile(string text, Dictionary<string, string> tokens)
        {
            var dates = new Dictionary<string, string>(StringComparer.Ordinal);
            var ids = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            tokens["{root}"] = Path.GetFileName(_root);
            var masked = text.Replace(Path.GetFileName(_root), "{root}", StringComparison.Ordinal);
            masked = Regex.Replace(masked, @"http://[0-9.]+:\d+/", match =>
            {
                tokens["{endpoint}"] = match.Value["http://".Length..^1];

                return "http://{endpoint}/";
            });
            masked = Regex.Replace(masked, @"\d{4}-\d{2}-\d{2}T[\d:.]+Z?", match => Token(dates, tokens, match.Value, "date"));
            masked = Regex.Replace(
                masked,
                "[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}",
                match => Token(ids, tokens, match.Value, "id"));

            return masked;

            static string Token(Dictionary<string, string> seen, Dictionary<string, string> tokens, string value, string kind)
            {
                if (!seen.TryGetValue(value, out var token))
                {
                    token = $"{{{kind}-{seen.Count + 1}}}";
                    seen.Add(value, token);
                    tokens[token] = value;
                }

                return token;
            }
        }

        // The text between Result's tags exactly as it arrived, or empty for a response that carries none.
        private static string ResultText(string body)
        {
            var start = body.IndexOf("<Result>", StringComparison.Ordinal);
            var end = body.IndexOf("</Result>", StringComparison.Ordinal);

            return start < 0 || end < start
                ? string.Empty
                : body[(start + "<Result>".Length)..end];
        }

        // Undoes the rendering on the capture's body: this run's values back in place of the masks, the DIDL joined
        // up again and the platform's newline restored - so what is left is what the server must have sent.
        private static int LengthOfCapturedBody(string capture, Dictionary<string, string> tokens)
        {
            var body = capture[(capture.IndexOf("\n\n", StringComparison.Ordinal) + 2)..];

            foreach (var (token, value) in tokens)
            {
                body = body.Replace(token, value, StringComparison.Ordinal);
            }

            body = body
                .Replace("&gt;\n&lt;", "&gt;&lt;", StringComparison.Ordinal)
                .Replace("\n", Environment.NewLine, StringComparison.Ordinal);

            return Encoding.UTF8.GetByteCount(body);
        }

        // Environment variables win over config.json and the command line, so the ones the Host reads are pinned
        // to this fixture's folder, as RestartReleasesHostTest does. Returns the previous values for restoring.
        private (string Name, string? Value)[] OverrideEnvironment()
        {
            (string Name, string? Value)[] overrides =
            [
                ("DLNA_CONFIG_FILE", Path.Combine(_root, "config.json")),
                ("DLNA_INITIAL_SOURCE_FOLDER", null),
                ("ConnectionStrings__DlnaDatabase", $"Data Source={Path.Combine(_root, "dlna.sqlite")};Pooling=False"),
            ];
            var previous = new (string Name, string? Value)[overrides.Length];

            for (var i = 0; i < overrides.Length; i++)
            {
                previous[i] = (overrides[i].Name, Environment.GetEnvironmentVariable(overrides[i].Name));
                Environment.SetEnvironmentVariable(overrides[i].Name, overrides[i].Value);
            }

            return previous;
        }

        // The settings the captures depend on are stated rather than inherited from the shipped defaults.
        private string[] WriteHostConfiguration(string media)
        {
            var (mediaPort, adminPort) = FreePorts();
            _mediaPort = mediaPort;

            var configuration = new
            {
                // Lets the Browse middleware's Debug line through to the recording provider.
                Logging = new
                {
                    LogLevel = new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        [typeof(BrowseSoapMiddleware).FullName!] = "Debug",
                    },
                },
                Dlna = new
                {
                    Server = new { Port = mediaPort, AdminPort = adminPort, FriendlyName = "ZEN DLNA Server (wire capture)" },
                    Library = new
                    {
                        SourceFolders = new[] { media },
                        MediaFileExtensions = new Dictionary<string, object>(StringComparer.Ordinal)
                        {
                            [".mkv"] = new { Mime = "VideoXMatroska" },
                        },
                        SubtitleFileExtensions = new Dictionary<string, string>(StringComparer.Ordinal)
                        {
                            [".srt"] = "Video",
                        },
                        RecentlyAddedCount = 10,
                    },
                    Compatibility = new
                    {
                        SendSubtitles = true,
                        MaxBrowseRequestedCount = 32,
                        AnswerBrowseOutsideSoapCore = _answerBrowseOutsideSoapCore,
                    },
                },
            };
            File.WriteAllText(Path.Combine(_root, "config.json"), JsonSerializer.Serialize(configuration));

            return
            [
                "--applicationName", typeof(Program).Assembly.GetName().Name!,
                "--environment", "Production",
                "--contentRoot", _root,
            ];
        }

        // Both listeners are held until both ports are read, so the two differ - the Host refuses equal ports.
        private static (int Media, int Admin) FreePorts()
        {
            var media = new TcpListener(IPAddress.Loopback, 0);
            var admin = new TcpListener(IPAddress.Loopback, 0);

            try
            {
                media.Start();
                admin.Start();

                return (((IPEndPoint)media.LocalEndpoint).Port, ((IPEndPoint)admin.LocalEndpoint).Port);
            }
            finally
            {
                media.Stop();
                admin.Stop();
            }
        }
    }
}
