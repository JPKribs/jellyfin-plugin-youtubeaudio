using System;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.YouTubeAudio.Api;

/// <summary>
/// Sets the headers of an installable user page, which runs on Jellyfin's origin and holds
/// its viewer's token.
/// </summary>
public static partial class UserPageGuard
{
    /// <summary>
    /// Lets only the page's own scripts run and only this server be called, and has the browser check for a newer copy
    /// each time the page opens.
    /// </summary>
    /// <param name="controller">The controller that serves the page.</param>
    /// <param name="page">The page, whose script tags each get the response's nonce.</param>
    /// <returns>The page.</returns>
    public static ContentResult Secure(ControllerBase controller, ContentResult page)
    {
        ArgumentNullException.ThrowIfNull(controller);
        ArgumentNullException.ThrowIfNull(page);

        // Only the page's own scripts run (each tag carrying this response's nonce, and the modules they import under
        // it, so no other script on the server can be loaded into it), it calls only this server, and no other site can
        // frame it. Styles may come from wherever the server's
        // custom CSS imports them.
        var nonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(18));
        var headers = controller.Response.Headers;
        headers["Content-Security-Policy"] = "default-src 'self'; script-src 'nonce-" + nonce + "'; style-src 'self' 'unsafe-inline' https:; "
            + "img-src 'self' https: data: blob:; font-src 'self' https: data:; connect-src 'self'; media-src 'self'; object-src 'none'; "
            + "worker-src 'self'; manifest-src 'self'; base-uri 'self'; form-action 'self'; frame-ancestors 'self'";

        // The page holds no one's data and no token in its address (the token is read from the web client's own
        // storage), so instead of never being kept (no-store), it's kept by the browser alone and checked with the
        // server each time it's opened: going back to it from a title in the web client then restores it as it was
        // left, rather than loading it again.
        headers["Cache-Control"] = "no-cache, private";
        page.Content = WithNonce(page.Content ?? string.Empty, nonce);
        return page;
    }

    /// <summary>Gives every script tag on a page the response's nonce.</summary>
    /// <param name="html">The page.</param>
    /// <param name="nonce">The nonce.</param>
    /// <returns>The page with each script tag carrying the nonce.</returns>
    internal static string WithNonce(string html, string nonce)
    {
        ArgumentNullException.ThrowIfNull(html);
        return ScriptTag().Replace(html, "<script nonce=\"" + nonce + "\"");
    }

    [GeneratedRegex(@"<script(?=[\s>])", RegexOptions.IgnoreCase)]
    private static partial Regex ScriptTag();
}
