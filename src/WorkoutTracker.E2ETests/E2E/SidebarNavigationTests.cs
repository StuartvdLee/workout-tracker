using Microsoft.Playwright;
using WorkoutTracker.E2ETests.Infrastructure;
using Xunit;

namespace WorkoutTracker.E2ETests.E2E;

[Collection("E2E")]
public class SidebarNavigationTests
{
    private readonly WebAppFixture _webApp;
    private readonly PlaywrightFixture _playwright;

    public SidebarNavigationTests(WebAppFixture webApp, PlaywrightFixture playwright)
    {
        _webApp = webApp;
        _playwright = playwright;
    }

    private async Task<IPage> CreatePageAsync()
    {
        var page = await _playwright.Browser.NewPageAsync(new BrowserNewPageOptions
        {
            ViewportSize = new ViewportSize { Width = 1024, Height = 768 },
        });
        await page.GotoAsync(_webApp.BaseUrl);
        await page.WaitForLoadStateAsync(LoadState.DOMContentLoaded);
        return page;
    }

    [Fact]
    public async Task Sidebar_IsVisible_WithSevenMenuItems()
    {
        var page = await CreatePageAsync();

        var sidebar = page.Locator(".sidebar");
        await Expect(sidebar).ToBeVisibleAsync();

        var links = page.Locator(".sidebar__link");
        await Expect(links).ToHaveCountAsync(7);

        await page.CloseAsync();
    }

    [Fact]
    public async Task Sidebar_MenuItems_HaveIconsAndLabels()
    {
        var page = await CreatePageAsync();

        var labels = page.Locator(".sidebar__label");
        var texts = await labels.AllTextContentsAsync();
        Assert.Equal(["Let's go!", "Workouts", "Exercises", "Muscles", "History", "Statistics", "Weekly goal"], texts);

        var icons = page.Locator(".sidebar__icon");
        await Expect(icons).ToHaveCountAsync(7);

        await page.CloseAsync();
    }

    [Fact]
    public async Task ClickingMenuItem_UpdatesContentAndUrl()
    {
        var page = await CreatePageAsync();

        await Expect(page.Locator("#weekly-goal")).ToHaveCountAsync(0);
        await page.Locator(".sidebar__link[data-page='weekly-goal']").ClickAsync();
        await Expect(page.Locator(".weekly-goal-page__title")).ToHaveTextAsync("Weekly goal");
        await Expect(page.Locator("#weekly-goal-result")).ToBeVisibleAsync();
        Assert.EndsWith("/weekly-goal", page.Url);
        Assert.Equal("page", await page.Locator(".sidebar__link[data-page='weekly-goal']").GetAttributeAsync("aria-current"));

        await page.Locator(".sidebar__link[data-page='workouts']").ClickAsync();
        await Expect(page.Locator(".workouts-page__title")).ToHaveTextAsync("Workouts");
        Assert.EndsWith("/workouts", page.Url);

        await page.Locator(".sidebar__link[data-page='exercises']").ClickAsync();
        await Expect(page.Locator(".exercises-page__title")).ToHaveTextAsync("Exercises");
        Assert.EndsWith("/exercises", page.Url);

        await page.Locator(".sidebar__link[data-page='home']").ClickAsync();
        await Expect(page.Locator("#workout-form")).ToBeVisibleAsync();

        await page.CloseAsync();
    }

    [Fact]
    public async Task ActiveLink_GetsActiveClass_AndAriaCurrent()
    {
        var page = await CreatePageAsync();

        // Home is active by default
        var homeLink = page.Locator(".sidebar__link[data-page='home']");
        await Expect(homeLink).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("sidebar__link--active"));
        Assert.Equal("page", await homeLink.GetAttributeAsync("aria-current"));

        // Navigate to workouts
        await page.Locator(".sidebar__link[data-page='workouts']").ClickAsync();
        var workoutsLink = page.Locator(".sidebar__link[data-page='workouts']");
        await Expect(workoutsLink).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("sidebar__link--active"));
        Assert.Equal("page", await workoutsLink.GetAttributeAsync("aria-current"));

        // Home should no longer be active
        await Expect(homeLink).Not.ToHaveClassAsync(new System.Text.RegularExpressions.Regex("sidebar__link--active"));
        Assert.Null(await homeLink.GetAttributeAsync("aria-current"));

        await page.CloseAsync();
    }

    [Fact]
    public async Task DeepLink_Workouts_ShowsCorrectContent()
    {
        var page = await _playwright.Browser.NewPageAsync(new BrowserNewPageOptions
        {
            ViewportSize = new ViewportSize { Width = 1024, Height = 768 },
        });
        await page.GotoAsync($"{_webApp.BaseUrl}/workouts");
        await page.WaitForLoadStateAsync(LoadState.DOMContentLoaded);

        await Expect(page.Locator(".workouts-page__title")).ToHaveTextAsync("Workouts");

        var workoutsLink = page.Locator(".sidebar__link[data-page='workouts']");
        await Expect(workoutsLink).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("sidebar__link--active"));

        await page.CloseAsync();
    }

    [Fact]
    public async Task DeepLink_WeeklyGoal_ShowsCorrectContent()
    {
        var page = await _playwright.Browser.NewPageAsync();
        await page.GotoAsync($"{_webApp.BaseUrl}/weekly-goal");
        await Expect(page.Locator(".weekly-goal-page__title")).ToHaveTextAsync("Weekly goal");
        await Expect(page.Locator("#weekly-goal-result")).ToBeVisibleAsync();
        Assert.Equal("page", await page.Locator(".sidebar__link[data-page='weekly-goal']").GetAttributeAsync("aria-current"));
        await page.ReloadAsync();
        await Expect(page.Locator("#weekly-goal-result")).ToBeVisibleAsync();
        await page.CloseAsync();
    }

    [Fact]
    public async Task MobileSidebar_OpensWeeklyGoalAndClosesNavigation()
    {
        var page = await _playwright.Browser.NewPageAsync(new BrowserNewPageOptions
        {
            ViewportSize = new ViewportSize { Width = 375, Height = 812 },
        });
        await page.GotoAsync(_webApp.BaseUrl);
        await page.GetByRole(AriaRole.Button, new() { Name = "Toggle navigation" }).ClickAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "Weekly goal" }).ClickAsync();
        await Expect(page.Locator(".weekly-goal-page__title")).ToHaveTextAsync("Weekly goal");
        await Expect(page.Locator("#weekly-goal-result")).ToBeVisibleAsync();
        await Expect(page.Locator(".topbar__toggle")).ToHaveAttributeAsync("aria-expanded", "false");
        Assert.Equal("page", await page.Locator(".sidebar__link[data-page='weekly-goal']").GetAttributeAsync("aria-current"));
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= document.documentElement.clientWidth"));
        await page.CloseAsync();
    }

    [Theory]
    [InlineData(812)]
    [InlineData(700)]
    public async Task ShortLandscape_SidebarScrollsToWeeklyGoal(int width)
    {
        var page = await _playwright.Browser.NewPageAsync(new BrowserNewPageOptions
        {
            ViewportSize = new ViewportSize { Width = width, Height = 375 },
        });
        await page.GotoAsync(_webApp.BaseUrl);
        if (width < 768)
            await page.Locator(".topbar__toggle").ClickAsync();

        var nav = page.Locator(".sidebar__nav");
        var weeklyGoal = page.Locator(".sidebar__link[data-page='weekly-goal']");
        await nav.HoverAsync();
        await page.Mouse.WheelAsync(0, 600);
        await page.WaitForFunctionAsync("document.querySelector('.sidebar__nav').scrollTop > 0", null,
            new PageWaitForFunctionOptions { Timeout = 3000 });

        var navBounds = await nav.BoundingBoxAsync();
        var linkBounds = await weeklyGoal.BoundingBoxAsync();
        Assert.NotNull(navBounds);
        Assert.NotNull(linkBounds);
        Assert.True(linkBounds.Y >= navBounds.Y && linkBounds.Y + linkBounds.Height <= navBounds.Y + navBounds.Height);
        Assert.True(linkBounds.Y + linkBounds.Height <= 375);

        await weeklyGoal.ClickAsync();
        await Expect(page.Locator(".weekly-goal-page__title")).ToHaveTextAsync("Weekly goal");
        Assert.EndsWith("/weekly-goal", page.Url);
        if (width < 768)
            await Expect(page.Locator(".topbar__toggle")).ToHaveAttributeAsync("aria-expanded", "false");

        await page.CloseAsync();
    }

    [Theory]
    [InlineData(812)]
    [InlineData(700)]
    public async Task ShortLandscape_KeyboardCanReachWeeklyGoal(int width)
    {
        var page = await _playwright.Browser.NewPageAsync(new BrowserNewPageOptions
        {
            ViewportSize = new ViewportSize { Width = width, Height = 375 },
        });
        await page.GotoAsync(_webApp.BaseUrl);
        if (width < 768)
            await page.Locator(".topbar__toggle").ClickAsync();

        await page.Locator(".sidebar__link[data-page='home']").FocusAsync();
        for (var i = 0; i < 6; i++)
            await page.Keyboard.PressAsync("Tab");

        var weeklyGoal = page.Locator(".sidebar__link[data-page='weekly-goal']");
        await Expect(weeklyGoal).ToBeFocusedAsync();
        var bounds = await weeklyGoal.BoundingBoxAsync();
        Assert.NotNull(bounds);
        Assert.True(bounds.Y >= 0 && bounds.Y + bounds.Height <= 375);
        await page.Keyboard.PressAsync("Enter");
        await Expect(page.Locator(".weekly-goal-page__title")).ToHaveTextAsync("Weekly goal");
        if (width < 768)
            await Expect(page.Locator(".topbar__toggle")).ToHaveAttributeAsync("aria-expanded", "false");

        await page.CloseAsync();
    }

    [Fact]
    public async Task DeepLink_Exercises_ShowsCorrectContent()
    {
        var page = await _playwright.Browser.NewPageAsync(new BrowserNewPageOptions
        {
            ViewportSize = new ViewportSize { Width = 1024, Height = 768 },
        });
        await page.GotoAsync($"{_webApp.BaseUrl}/exercises");
        await page.WaitForLoadStateAsync(LoadState.DOMContentLoaded);

        await Expect(page.Locator(".exercises-page__title")).ToHaveTextAsync("Exercises");

        var exercisesLink = page.Locator(".sidebar__link[data-page='exercises']");
        await Expect(exercisesLink).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("sidebar__link--active"));

        await page.CloseAsync();
    }

    [Fact]
    public async Task UnknownRoute_RedirectsToHome()
    {
        var page = await _playwright.Browser.NewPageAsync(new BrowserNewPageOptions
        {
            ViewportSize = new ViewportSize { Width = 1024, Height = 768 },
        });
        await page.GotoAsync($"{_webApp.BaseUrl}/nonexistent");
        await page.WaitForLoadStateAsync(LoadState.DOMContentLoaded);

        await Expect(page.Locator("#workout-form")).ToBeVisibleAsync();

        var homeLink = page.Locator(".sidebar__link[data-page='home']");
        await Expect(homeLink).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("sidebar__link--active"));

        await page.CloseAsync();
    }

    [Fact]
    public async Task BrowserBackForward_UpdatesActiveState()
    {
        var page = await CreatePageAsync();

        await page.Locator(".sidebar__link[data-page='workouts']").ClickAsync();
        await Expect(page.Locator(".workouts-page__title")).ToHaveTextAsync("Workouts");

        await page.Locator(".sidebar__link[data-page='exercises']").ClickAsync();
        await Expect(page.Locator(".exercises-page__title")).ToHaveTextAsync("Exercises");

        await page.GoBackAsync();
        await Expect(page.Locator(".workouts-page__title")).ToHaveTextAsync("Workouts");
        var workoutsLink = page.Locator(".sidebar__link[data-page='workouts']");
        await Expect(workoutsLink).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("sidebar__link--active"));

        await page.GoForwardAsync();
        await Expect(page.Locator(".exercises-page__title")).ToHaveTextAsync("Exercises");

        await page.CloseAsync();
    }

    private static ILocatorAssertions Expect(ILocator locator) =>
        Assertions.Expect(locator);
}
