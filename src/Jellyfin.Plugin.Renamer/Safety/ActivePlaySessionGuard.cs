using System;
using System.Linq;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Session;

namespace Jellyfin.Plugin.Renamer.Safety;

/// <summary>
/// Service to verify if media items are currently involved in active client playback or transcoding.
/// </summary>
public class ActivePlaySessionGuard
{
    private readonly ISessionManager _sessionManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="ActivePlaySessionGuard"/> class.
    /// </summary>
    /// <param name="sessionManager">The Jellyfin session manager.</param>
    public ActivePlaySessionGuard(ISessionManager sessionManager)
    {
        _sessionManager = sessionManager ?? throw new ArgumentNullException(nameof(sessionManager));
    }

    /// <summary>
    /// Checks whether the specified item is currently in active playback.
    /// </summary>
    /// <param name="item">The media item.</param>
    /// <param name="activeUser">Outputs the username or client playing the item if active.</param>
    /// <returns>True if active in playback; otherwise, false.</returns>
    public bool IsActive(BaseItem item, out string? activeUser)
    {
        activeUser = null;
        if (item == null)
        {
            return false;
        }

        Guid itemId = item.Id;
        var sessions = _sessionManager.Sessions;
        if (sessions == null)
        {
            return false;
        }

        foreach (var session in sessions)
        {
            if (session.NowPlayingItem != null && session.NowPlayingItem.Id == itemId)
            {
                activeUser = !string.IsNullOrWhiteSpace(session.UserName)
                    ? session.UserName
                    : session.Client ?? session.DeviceName ?? "Active Client";
                return true;
            }
        }

        return false;
    }
}
