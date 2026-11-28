using OpenQA.Selenium;

namespace DlnaServer.UiTests
{
    /// <summary>
    /// The restart is driven only armed and cancelled: confirming it - or the page's stop and rebuild
    /// actions - would end or empty the one Host the whole run shares. Allowing the next scan's removals is
    /// confirmed, because all it does to that Host is one scan over an unchanged media tree.
    /// </summary>
    [TestFixture]
    internal sealed class MaintenancePageTest
    {
        private const string ServerPanel = "//h2[normalize-space()='Server']/..";
        private const string HeldBackPanel = "//h2[normalize-space()='Removals held back']/..";

        private static AdminBrowser Browser => UiTestSetup.Browser;

        [TearDown]
        public void TearDown()
        {
            Browser.CheckAfterTest();
        }

        [Test]
        public void ArmRestart_ThenCancel_DisarmsTheRestart()
        {
            // Arrange
            var restart = By.XPath($"{ServerPanel}//button[normalize-space()='Restart server']");
            var confirm = By.XPath($"{ServerPanel}//button[normalize-space()='Confirm restart']");
            var cancel = By.XPath($"{ServerPanel}//button[normalize-space()='Cancel']");
            var stop = By.XPath($"{ServerPanel}//button[normalize-space()='Stop server']");
            Browser.Open(path: "/admin/maintenance");
            Browser.ActUntil(
                action: () => Browser.Driver.FindElement(restart).Click(),
                done: () => Browser.IsDisplayed(by: confirm),
                because: "the first click on Restart server arms it and offers the confirmation");

            // Act
            // Assert
            Browser.ActUntil(
                action: () => Browser.Driver.FindElement(cancel).Click(),
                done: () => Browser.IsDisplayed(by: restart) && !Browser.IsPresent(by: confirm),
                because: "cancelling disarms the restart rather than leaving the confirm button armed");
            Browser.IsDisplayed(by: stop).Should().BeTrue(
                "because a pair given a second action still offers it beside the first");
        }

        [Test]
        public void AllowNextDeletions_ArmThenConfirm_ShowsTheNotice()
        {
            // Arrange
            var allow = By.XPath($"{HeldBackPanel}//button[normalize-space()='Allow the next scan to remove them']");
            var confirm = By.XPath($"{HeldBackPanel}//button[normalize-space()='Confirm']");
            var notice = By.XPath($"{HeldBackPanel}//*[contains(normalize-space(), 'may remove past the limit, once')]");
            Browser.Open(path: "/admin/maintenance");
            Browser.ActUntil(
                action: () => Browser.Driver.FindElement(allow).Click(),
                done: () => Browser.IsDisplayed(by: confirm),
                because: "the first click arms the override and offers the confirmation");

            // Act
            // Assert
            Browser.ActUntil(
                action: () => Browser.Driver.FindElement(confirm).Click(),
                done: () => Browser.IsDisplayed(by: notice) && !Browser.IsPresent(by: confirm),
                because: "confirming lets the next scan through and says so in the panel that asked");
            Browser.Driver.FindElements(By.XPath($"{HeldBackPanel}//button")).Should().ContainSingle(
                "because a pair given no second action offers only the first, not an empty second button");
        }
    }
}
