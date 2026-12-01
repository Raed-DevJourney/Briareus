using System.Text.RegularExpressions;
using Microsoft.Playwright;
using Xunit;
using static Briareus.UiTests.MarkdownWebTests;
using static Microsoft.Playwright.Assertions;

namespace Briareus.UiTests;

/// <summary>Verifies that visual Markdown table edits survive a document reload and preview.</summary>
public sealed class MarkdownTableWebTests
{
    /// <summary>Inserts and resizes a table, protects cell content, and checks the persisted settings.</summary>
    [DesktopFact]
    public async Task VisualEditor_RoundTripsEditableTable()
    {
        await WithPageAsync(async page =>
        {
            await SendAsync(page, new { type = "load", markdown = "", revision = 1 });
            var editor = page.GetByRole(AriaRole.Textbox, new() { Name = "Formatted Markdown editor" });
            var table = editor.Locator("table");
            var dialog = page.GetByRole(AriaRole.Dialog);
            var rows = dialog.GetByLabel("Rows", new() { Exact = true });
            var columns = dialog.GetByLabel("Columns", new() { Exact = true });
            var border = dialog.GetByLabel("Border width (px)");

            await page.GetByRole(AriaRole.Button, new() { Name = "Insert table" }).ClickAsync();
            await rows.FillAsync("2");
            await columns.FillAsync("2");
            await dialog.GetByLabel("Table width (%)").FillAsync("70");
            await border.FillAsync("2");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Insert table" }).ClickAsync();
            await Expect(table.Locator("th")).ToHaveCountAsync(2);
            await Expect(table.Locator("td").First).ToHaveCSSAsync("border-top-width", "2px");

            await table.Locator("td").Last.ClickAsync();
            await page.Keyboard.TypeAsync("Keep me");
            await page.GetByRole(AriaRole.Button, new() { Name = "Edit table" }).ClickAsync();
            var apply = dialog.GetByRole(AriaRole.Button, new() { Name = "Apply changes" });
            await rows.FillAsync("1");
            await apply.ClickAsync();
            await Expect(dialog.GetByRole(AriaRole.Alert)).ToHaveTextAsync(new Regex("^Clear the cells"));

            await rows.FillAsync("3");
            await columns.FillAsync("3");
            await border.FillAsync("0");
            await apply.ClickAsync();
            await Expect(table.Locator("tr")).ToHaveCountAsync(3);
            await Expect(table.Locator("th")).ToHaveCountAsync(3);
            await Expect(table.Locator("td").Nth(1)).ToHaveTextAsync("Keep me");
            await Expect(table.Locator("td").First).ToHaveCSSAsync("border-top-width", "0px");

            var header = await table.Locator("th").First.BoundingBoxAsync();
            Assert.NotNull(header);
            var edge = header.X + header.Width;
            var center = header.Y + header.Height / 2;
            await page.Mouse.MoveAsync(edge - 3, center);
            await page.Mouse.DownAsync();
            await page.Mouse.MoveAsync(edge + 45, center, new() { Steps = 5 });
            await page.Mouse.UpAsync();

            await page.GetByRole(AriaRole.Tab, new() { Name = "Source" }).ClickAsync();
            var source = page.GetByRole(AriaRole.Textbox, new() { Name = "Markdown source" });
            await Expect(source).ToHaveValueAsync(new Regex("<!-- briareus-table width=70 border=0 cols=[0-9]+,0,0 -->"));
            var savedMarkdown = await source.InputValueAsync();
            await SendAsync(page, new { type = "load", markdown = savedMarkdown, revision = 2 });

            await page.GetByRole(AriaRole.Tab, new() { Name = "Write" }).ClickAsync();
            await Expect(table.Locator("tr")).ToHaveCountAsync(3);
            await Expect(table.Locator("td").Nth(1)).ToHaveTextAsync("Keep me");
            await page.GetByRole(AriaRole.Tab, new() { Name = "Preview" }).ClickAsync();
            var preview = page.Locator("#preview-content table");
            await Expect(preview.Locator("td").Nth(1)).ToHaveTextAsync("Keep me");
            await Expect(preview.Locator("td").First).ToHaveCSSAsync("border-top-width", "0px");
            Assert.Equal("70%", await preview.EvaluateAsync<string>("table => table.style.getPropertyValue('--briareus-table-width')"));
        });
    }
}
