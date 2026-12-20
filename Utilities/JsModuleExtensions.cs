using Microsoft.JSInterop;

namespace personal_website_blazor.Utilities;

internal static class JsModuleExtensions
{
    public static async ValueTask DisposeModuleAsync(this IJSObjectReference module)
    {
        try { await module.DisposeAsync(); }
        catch (JSDisconnectedException) { /* Closing a tab ends the circuit before component disposal. */ }
    }
}
