using System.Reflection;
using DlnaServer.Admin.Shared;
using DlnaServer.Core.Contracts;
using DlnaServer.Core.Dlna;
using DlnaServer.Core.Hosting;
using DlnaServer.Core.Subtitles;
using Microsoft.Extensions.Logging.Abstractions;

namespace DlnaServer.IntegrationTests
{
    /// <summary>
    /// The subtitle editor links a path to the file it was checked for, even when Preview steps to the next
    /// file while the check waits on a slow drive.
    /// </summary>
    /// <remarks>
    /// The component is driven directly, without a renderer: its handlers never call <c>StateHasChanged</c>,
    /// and the lifecycle method and the handler are reached by name because Razor makes them private.
    /// </remarks>
    [TestFixture]
    internal sealed class SubtitleEditorTest
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

        [Test]
        public async Task Add_WhenThePageStepsToAnotherFileDuringTheCheck_LinksTheFileTheCheckRanFor()
        {
            // Arrange
            var subtitles = new FakeSubtitleRepository();
            var checker = new BlockingSubtitleFileChecker();
            using var gate = new LibraryIndexLock();
            var editor = CreateEditor(subtitles, checker, gate);
            var first = CreateFile("first");
            var second = CreateFile("second");

            await ShowAsync(editor, first);
            typeof(SubtitleEditor).GetField("_path", Private)!.SetValue(editor, "first.en.srt");

            // Act
            var add = (Task)typeof(SubtitleEditor).GetMethod("AddAsync", Private)!.Invoke(editor, null)!;
            await checker.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await ShowAsync(editor, second);
            checker.Release.SetResult();
            await add.WaitAsync(TimeSpan.FromSeconds(10));

            // Assert
            subtitles.AddedManually.Should().Equal([(first.PublicId, "first.en.srt")],
                "because the path was checked against the first file's folder, and linking it to the file shown "
                + "when the check came back served one film's subtitles with another");
        }

        private static SubtitleEditor CreateEditor(
            FakeSubtitleRepository subtitles,
            BlockingSubtitleFileChecker checker,
            LibraryIndexLock gate)
        {
            var editor = new SubtitleEditor();

            Inject(editor, "Subtitles", subtitles);
            Inject(editor, "Checker", checker);
            Inject(editor, "Changes", new LibraryChangeSignal());
            Inject(editor, "Logger", NullLogger<SubtitleEditor>.Instance);
            Inject(editor, "Gate", gate);

            return editor;
        }

        private static void Inject(SubtitleEditor editor, string name, object service)
        {
            var property = typeof(SubtitleEditor).GetProperty(name, Private)
                ?? typeof(SubtitleEditor).BaseType!.GetProperty(name, Private);

            property!.SetValue(editor, service);
        }

        // What Preview does when it steps to a file: hand the same editor instance the new one.
        private static Task ShowAsync(SubtitleEditor editor, MediaFileDto file)
        {
            // No renderer is setting parameters here; the test plays its part.
#pragma warning disable BL0005
            editor.File = file;
#pragma warning restore BL0005

            return (Task)typeof(SubtitleEditor).GetMethod("OnParametersSetAsync", Private)!.Invoke(editor, null)!;
        }

        private static MediaFileDto CreateFile(string name)
        {
            var date = new DateTime(2026, 12, 2, 8, 0, 0, DateTimeKind.Utc);

            return new MediaFileDto
            {
                PublicId = Guid.NewGuid(),
                FullPath = Path.Combine(Path.GetTempPath(), "films", name + ".mkv"),
                FileName = name + ".mkv",
                Title = name,
                Extension = ".mkv",
                Mime = DlnaMime.VideoXMatroska,
                UpnpClass = DlnaItemClass.VideoItem,
                SizeInBytes = 4,
                FileCreatedUtc = date,
                FileModifiedUtc = date,
                CreatedUtc = date,
                IsExcludedFromCache = false,
                HasSubtitleTracks = false,
                HasSubtitleFiles = false,
                ContentStamp = "4:1",
            };
        }

        /// <summary>
        /// Accepts every path, but only once the test lets it - the stand-in for a drive spinning up.
        /// </summary>
        private sealed class BlockingSubtitleFileChecker : ISubtitleFileChecker
        {
            public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

            public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

            public bool TryCheck(string mediaDirectory, string? input, out string relativePath, out string problem)
            {
                Entered.TrySetResult();
                Release.Task.Wait(TimeSpan.FromSeconds(10));

                relativePath = input ?? string.Empty;
                problem = string.Empty;

                return true;
            }
        }
    }
}
