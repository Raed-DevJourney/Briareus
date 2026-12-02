using Microsoft.Web.WebView2.Core;
using Xunit;

namespace Briareus.Tests;

/// <summary>Marks tests that start a real embedded browser and therefore need the WebView2 Runtime.</summary>
internal sealed class WebView2FactAttribute : FactAttribute
{
    /// <summary>Skips the test, rather than failing it, on a computer without the WebView2 Runtime.</summary>
    public WebView2FactAttribute()
    {
        try
        {
            _ = CoreWebView2Environment.GetAvailableBrowserVersionString();
        }
        catch (WebView2RuntimeNotFoundException)
        {
            Skip = "Install the Microsoft Edge WebView2 Runtime to run embedded browser tests.";
        }
    }
}
