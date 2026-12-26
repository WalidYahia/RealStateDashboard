using FirebaseAdmin;
using FirebaseAdmin.Messaging;
using Google.Apis.Auth.OAuth2;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RealState.Application.Notifications;

namespace RealState.Infrastructure.Services.Push;

/// <summary>
/// Firebase Cloud Messaging sender (HTTP v1 API through the Firebase Admin SDK). Configured by
/// <c>Firebase:CredentialsFile</c> (path to the service-account JSON, absolute or relative to the app folder) or
/// <c>Firebase:CredentialsJson</c> (the JSON itself, e.g. from an App Service setting). With neither, push is
/// disabled: notifications are still saved in-app, nothing is sent.
/// </summary>
public sealed class FcmPushSender : IPushSender
{
    /// <summary>Android notification channel the app must create (high importance).</summary>
    public const string AndroidChannelId = "tasks";

    private readonly FirebaseMessaging? _messaging;
    private readonly ILogger<FcmPushSender> _logger;

    public FcmPushSender(IConfiguration config, IHostEnvironment env, ILogger<FcmPushSender> logger)
    {
        _logger = logger;
        try
        {
            var credential = LoadCredential(config, env);
            if (credential is null)
            {
                _logger.LogInformation("Push notifications are disabled: set Firebase:CredentialsFile or Firebase:CredentialsJson.");
                return;
            }
            var app = FirebaseApp.GetInstance("realstate") ?? FirebaseApp.Create(new AppOptions
            {
                Credential = credential,
                ProjectId = string.IsNullOrWhiteSpace(config["Firebase:ProjectId"]) ? null : config["Firebase:ProjectId"]
            }, "realstate");
            _messaging = FirebaseMessaging.GetMessaging(app);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Push notifications are disabled: the Firebase credentials could not be loaded.");
        }
    }

    private static GoogleCredential? LoadCredential(IConfiguration config, IHostEnvironment env)
    {
        var json = config["Firebase:CredentialsJson"];
        if (!string.IsNullOrWhiteSpace(json))
            return CredentialFactory.FromJson<ServiceAccountCredential>(json).ToGoogleCredential();
        var file = config["Firebase:CredentialsFile"];
        if (string.IsNullOrWhiteSpace(file)) return null;
        var path = Path.IsPathRooted(file) ? file : Path.Combine(env.ContentRootPath, file);
        return CredentialFactory.FromFile<ServiceAccountCredential>(path).ToGoogleCredential();
    }

    /// <summary>
    /// Android 1.6.0+: data-only, high priority, so the app's own handler shows it — Android draws a notification's small
    /// icon as a white silhouette, and only the large icon can carry the coloured logo, which a notification message
    /// from FCM can't set.
    /// </summary>
    private static Message AppDrawnAndroid(PushEnvelope push)
    {
        var data = new Dictionary<string, string>(push.Data) { ["title"] = push.Title, ["body"] = push.Body };
        return new Message
        {
            Token = push.Token,
            Data = data,
            Android = new AndroidConfig { Priority = Priority.High, TimeToLive = TimeSpan.FromDays(3) }
        };
    }

    public async Task<PushResult> SendAsync(PushEnvelope push, CancellationToken ct)
    {
        if (_messaging is null) return PushResult.Disabled;
        var message = push.AppDrawsAndroid ? AppDrawnAndroid(push) : new Message
        {
            Token = push.Token,
            Notification = new Notification { Title = push.Title, Body = push.Body },
            Data = push.Data,
            Android = new AndroidConfig
            {
                Priority = Priority.High,
                Notification = new AndroidNotification
                {
                    ChannelId = AndroidChannelId,
                    Sound = "default",
                    // The SDK otherwise sends 0001-01-01 as the event time, and Android shows "2032y" in the header.
                    EventTimestamp = DateTime.UtcNow,
                    // Monochrome status-bar icon + brand colour (res/drawable/ic_stat_notify in the app).
                    Icon = "ic_stat_notify",
                    Color = "#0E7FB8"
                }
            },
            Apns = new ApnsConfig { Aps = new Aps { Sound = "default" } },
            // Web build (iPhone home-screen app): the browser shows it; the service worker routes the tap.
            Webpush = new WebpushConfig
            {
                Notification = new WebpushNotification
                {
                    Title = push.Title, Body = push.Body,
                    Icon = "/app/icons/Icon-192.png",
                    Tag = push.Data.TryGetValue("notificationId", out var nid) ? nid : null
                },
                Headers = new Dictionary<string, string> { ["Urgency"] = "high" }
            }
        };
        try
        {
            await _messaging.SendAsync(message, ct);
            return PushResult.Sent;
        }
        catch (FirebaseMessagingException ex) when (ex.MessagingErrorCode is MessagingErrorCode.Unregistered
                                                        or MessagingErrorCode.SenderIdMismatch
                                                    || (ex.MessagingErrorCode is MessagingErrorCode.InvalidArgument
                                                        && ex.Message.Contains("registration token", StringComparison.OrdinalIgnoreCase)))
        {
            return PushResult.InvalidToken;
        }
        catch (FirebaseMessagingException ex)
        {
            _logger.LogWarning(ex, "FCM rejected a push to session {SessionId}: {Code}", push.SessionId, ex.MessagingErrorCode);
            return PushResult.Failed;
        }
    }
}
