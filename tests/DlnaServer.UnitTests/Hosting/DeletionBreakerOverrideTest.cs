using DlnaServer.Core.Hosting;

namespace DlnaServer.UnitTests.Hosting
{
    /// <summary>
    /// Covers the one-time override that lets a scan remove past the removal limit.
    /// </summary>
    /// <remarks>
    /// The limit is only as safe as this is one-shot: an override that answered true twice would wave
    /// a second, real incident through.
    /// </remarks>
    [TestFixture]
    internal sealed class DeletionBreakerOverrideTest
    {
        [Test]
        public void TryConsume_WhenNeverArmed_ReturnsFalse()
        {
            // Arrange
            var deletionOverride = new DeletionBreakerOverride();

            // Act
            var consumed = deletionOverride.TryConsume();

            // Assert
            consumed.Should().BeFalse(
                "because nobody asked for the limit to be lifted");
        }

        [Test]
        public void TryConsume_AfterArm_ReturnsTrueOnceThenFalse()
        {
            // Arrange
            var deletionOverride = new DeletionBreakerOverride();
            deletionOverride.Arm();

            // Act
            var first = deletionOverride.TryConsume();
            var second = deletionOverride.TryConsume();

            // Assert
            first.Should().BeTrue(
                "because the override was armed");
            second.Should().BeFalse(
                "because the first scan used it up");
        }

        [Test]
        public void Arm_Twice_IsConsumedOnce()
        {
            // Arrange
            var deletionOverride = new DeletionBreakerOverride();

            // Act
            deletionOverride.Arm();
            deletionOverride.Arm();

            // Assert
            deletionOverride.TryConsume().Should().BeTrue(
                "because the override was armed");
            deletionOverride.TryConsume().Should().BeFalse(
                "because arming twice is still one override, not two");
        }

        [Test]
        public async Task TryConsume_FromManyThreadsAfterOneArm_SucceedsExactlyOnce()
        {
            // Arrange
            const int Callers = 32;
            var deletionOverride = new DeletionBreakerOverride();
            deletionOverride.Arm();
            using var start = new ManualResetEventSlim(initialState: false);

            var callers = Enumerable.Range(0, Callers)
                .Select(_ => Task.Run(() =>
                {
                    start.Wait();

                    return deletionOverride.TryConsume();
                }))
                .ToArray();

            // Act
            start.Set();
            var results = await Task.WhenAll(callers);

            // Assert
            results.Count(static consumed => consumed).Should().Be(1,
                "because two scans racing for one override must not both remove past the limit");
        }
    }
}
