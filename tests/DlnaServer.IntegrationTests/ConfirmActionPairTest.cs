using DlnaServer.Admin.Shared;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace DlnaServer.IntegrationTests
{
    /// <summary>
    /// The pairing of <see cref="ConfirmActionPair"/>'s optional second action with its confirm label.
    /// </summary>
    /// <remarks>
    /// Rendered statically with <see cref="HtmlRenderer"/>, which runs the component's lifecycle without a
    /// browser - enough for a parameter check, which is all this is.
    /// </remarks>
    [TestFixture]
    internal sealed class ConfirmActionPairTest
    {
        [Test]
        public async Task Render_WithASecondLabelButNoSecondConfirmLabel_Throws()
        {
            // Arrange
            var parameters = new Dictionary<string, object?>
            {
                [nameof(ConfirmActionPair.FirstLabel)] = "Restart server",
                [nameof(ConfirmActionPair.FirstConfirmLabel)] = "Confirm restart",
                [nameof(ConfirmActionPair.SecondLabel)] = "Stop server",
            };

            // Act
            var render = () => RenderAsync(parameters: parameters);

            // Assert
            await render.Should().ThrowAsync<InvalidOperationException>(
                "because a second button with no confirm label would arm into an empty confirm button");
        }

        [Test]
        public async Task Render_WithBothSecondLabels_ShowsBothButtons()
        {
            // Arrange
            var parameters = new Dictionary<string, object?>
            {
                [nameof(ConfirmActionPair.FirstLabel)] = "Restart server",
                [nameof(ConfirmActionPair.FirstConfirmLabel)] = "Confirm restart",
                [nameof(ConfirmActionPair.SecondLabel)] = "Stop server",
                [nameof(ConfirmActionPair.SecondConfirmLabel)] = "Confirm stop",
            };

            // Act
            var html = await RenderAsync(parameters: parameters);

            // Assert
            html.Should().Contain("Restart server",
                "because the first action is always offered");
            html.Should().Contain("Stop server",
                "because a second action with both labels is offered beside the first");
        }

        [Test]
        public async Task Render_WithNoSecondAction_ShowsOneButton()
        {
            // Arrange
            var parameters = new Dictionary<string, object?>
            {
                [nameof(ConfirmActionPair.FirstLabel)] = "Allow the next scan to remove them",
                [nameof(ConfirmActionPair.FirstConfirmLabel)] = "Confirm",
            };

            // Act
            var html = await RenderAsync(parameters: parameters);

            // Assert
            html.Split("<button").Length.Should().Be(2,
                "because without a second action the pair is a single confirmable button");
        }

        private static async Task<string> RenderAsync(Dictionary<string, object?> parameters)
        {
            await using var services = new ServiceCollection().BuildServiceProvider();
            await using var renderer = new HtmlRenderer(services, NullLoggerFactory.Instance);

            return await renderer.Dispatcher.InvokeAsync(async () =>
            {
                var output = await renderer.RenderComponentAsync<ConfirmActionPair>(
                    ParameterView.FromDictionary(parameters));

                return output.ToHtmlString();
            });
        }
    }
}
