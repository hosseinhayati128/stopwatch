using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace StopwatchOverlay;

public sealed record TelegramSyncResult(
    bool Success,
    string? ErrorMessage = null,
    int? MessageId = null,
    string? ChatId = null);

public sealed record TelegramTestResult(
    bool Success,
    string Message,
    string? BotUsername = null);

public static partial class TelegramNotesSync
{
    private static readonly HttpClient SharedClient = new(new SocketsHttpHandler
    {
        SslOptions = new System.Net.Security.SslClientAuthenticationOptions
        {
            CertificateRevocationCheckMode = System.Security.Cryptography.X509Certificates.X509RevocationMode.NoCheck
        },
        ConnectTimeout = TimeSpan.FromSeconds(8)
    })
    {
        Timeout = TimeSpan.FromSeconds(20)
    };

    public static (string targetChatId, long? messageThreadId) ResolveDestination(
        AppSettings settings,
        NoteType type)
    {
        if (settings == null) throw new ArgumentNullException(nameof(settings));

        string? topicInput = type switch
        {
            NoteType.Todo => settings.TelegramTodosTopicId,
            NoteType.Reminder => settings.TelegramRemindersTopicId,
            NoteType.Note => settings.TelegramNotesTopicId,
            _ => null
        };

        return ResolveDestination(settings.TelegramChatId, topicInput);
    }

    public static (string targetChatId, long? messageThreadId) ResolveDestination(
        string defaultChatId,
        string? topicInput)
    {
        string baseChatId = (defaultChatId ?? "").Trim();
        string input = (topicInput ?? "").Trim();

        if (string.IsNullOrWhiteSpace(input))
        {
            return (baseChatId, null);
        }

        // Support explicit "chatId:topicId" format
        int colonIdx = input.IndexOf(':');
        if (colonIdx > 0 && colonIdx < input.Length - 1)
        {
            string explicitChat = input.Substring(0, colonIdx).Trim();
            string explicitTopic = input.Substring(colonIdx + 1).Trim();
            if (long.TryParse(explicitTopic, out long parsedThread))
            {
                return (explicitChat, parsedThread);
            }
            return (explicitChat, null);
        }

        // If input starts with '-' or '@', treat as an alternate Chat ID instead of a thread ID
        if (input.StartsWith("-", StringComparison.Ordinal) || input.StartsWith("@", StringComparison.Ordinal))
        {
            return (input, null);
        }

        // If numeric thread ID, use with default chat
        if (long.TryParse(input, out long threadId))
        {
            return (baseChatId, threadId);
        }

        return (baseChatId, null);
    }

    public static string FormatMessage(NoteType type, string text, DateTime time)
    {
        string safeText = type == NoteType.Todo ? FormattedTodoText.ToTelegramHtml(text.Trim()) : WebUtility.HtmlEncode(text.Trim());
        string timeStr = time.ToString("HH:mm");

        return type switch
        {
            NoteType.Todo => $"☑️ <b>Todo</b> ({timeStr})\n{safeText}",
            NoteType.Reminder => $"⏰ <b>Reminder</b> ({timeStr})\n{safeText}",
            NoteType.Note => $"📝 <b>Quick Note</b> ({timeStr})\n{safeText}",
            _ => $"📌 <b>Note</b> ({timeStr})\n{safeText}"
        };
    }

    public static async Task<TelegramSyncResult> SendNoteAsync(
        AppSettings settings,
        NoteType type,
        string text,
        DateTime? timestamp = null,
        HttpClient? httpClient = null,
        DateTime? dueAt = null)
    {
        if (settings == null) throw new ArgumentNullException(nameof(settings));

        if (string.IsNullOrWhiteSpace(settings.TelegramBotToken))
        {
            return new TelegramSyncResult(false, "Telegram Bot Token is not configured.");
        }

        if (string.IsNullOrWhiteSpace(settings.TelegramChatId))
        {
            return new TelegramSyncResult(false, "Telegram Chat ID is not configured.");
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            return new TelegramSyncResult(false, "Note text cannot be empty.");
        }

        var (targetChatId, threadId) = ResolveDestination(settings, type);
        if (string.IsNullOrWhiteSpace(targetChatId))
        {
            return new TelegramSyncResult(false, "Destination Chat ID is empty.");
        }

        DateTime time = timestamp ?? DateTime.Now;
        string messageText = FormatMessage(type, text, time);
        if (type == NoteType.Todo && dueAt.HasValue) messageText += $"\n<b>Due:</b> {dueAt:yyyy-MM-dd HH:mm}";

        return await SendTelegramMessageAsync(
            settings.TelegramBotToken,
            targetChatId,
            messageText,
            threadId,
            httpClient ?? SharedClient);
    }

    public static async Task<TelegramSyncResult> SendTelegramMessageAsync(
        string botToken,
        string chatId,
        string text,
        long? messageThreadId = null,
        HttpClient? httpClient = null)
    {
        try
        {
            var client = httpClient ?? SharedClient;
            string url = $"https://api.telegram.org/bot{botToken.Trim()}/sendMessage";

            var payload = new Dictionary<string, object>
            {
                ["chat_id"] = chatId.Trim(),
                ["text"] = text,
                ["parse_mode"] = "HTML"
            };

            if (messageThreadId.HasValue && messageThreadId.Value > 0)
            {
                payload["message_thread_id"] = messageThreadId.Value;
            }

            string json = JsonSerializer.Serialize(payload);
            using var content = new StringContent(json, Encoding.UTF8, "application/json");

            using var response = await client.PostAsync(url, content);
            string responseBody = await response.Content.ReadAsStringAsync();

            using var doc = JsonDocument.Parse(responseBody);
            var root = doc.RootElement;
            bool ok = root.TryGetProperty("ok", out var okProp) && okProp.GetBoolean();

            if (ok)
            {
                int? messageId = null;
                if (root.TryGetProperty("result", out var resultProp) &&
                    resultProp.TryGetProperty("message_id", out var idProp) &&
                    idProp.TryGetInt32(out int id))
                {
                    messageId = id;
                }
                string? actualChatId = null;
                if (root.TryGetProperty("result", out var sentMessage) && sentMessage.TryGetProperty("chat", out var chat) && chat.TryGetProperty("id", out var chatNumber))
                    actualChatId = chatNumber.ToString();
                return new TelegramSyncResult(true, null, messageId, actualChatId);
            }
            else
            {
                string desc = root.TryGetProperty("description", out var descProp)
                    ? descProp.GetString() ?? "Unknown error from Telegram API."
                    : "Unknown error from Telegram API.";
                return new TelegramSyncResult(false, desc);
            }
        }
        catch (Exception ex)
        {
            CrashLogger.LogRecoverable(ex, "TelegramNotesSync.SendTelegramMessageAsync");
            return new TelegramSyncResult(false, ex.Message);
        }
    }

    public static async Task<TelegramTestResult> TestConnectionAsync(
        AppSettings settings,
        HttpClient? httpClient = null)
    {
        if (settings == null) throw new ArgumentNullException(nameof(settings));

        if (string.IsNullOrWhiteSpace(settings.TelegramBotToken))
        {
            return new TelegramTestResult(false, "Bot Token cannot be empty.");
        }

        var client = httpClient ?? SharedClient;
        string token = settings.TelegramBotToken.Trim();

        // Step 1: Call getMe
        string getMeUrl = $"https://api.telegram.org/bot{token}/getMe";
        string botUsername = "Bot";
        try
        {
            using var getMeResponse = await client.GetAsync(getMeUrl);
            string getMeBody = await getMeResponse.Content.ReadAsStringAsync();
            using var getMeDoc = JsonDocument.Parse(getMeBody);
            var getMeRoot = getMeDoc.RootElement;

            bool getMeOk = getMeRoot.TryGetProperty("ok", out var okProp) && okProp.GetBoolean();
            if (!getMeOk)
            {
                string desc = getMeRoot.TryGetProperty("description", out var descProp)
                    ? descProp.GetString() ?? "Unauthorized"
                    : "Unauthorized";
                return new TelegramTestResult(false, $"Token invalid: {desc}");
            }

            if (getMeRoot.TryGetProperty("result", out var resProp) &&
                resProp.TryGetProperty("username", out var userProp))
            {
                botUsername = userProp.GetString() ?? "Bot";
            }
        }
        catch (Exception ex)
        {
            return new TelegramTestResult(false, $"Failed to connect to Telegram API: {ex.Message}");
        }

        // Step 2: Check Chat ID and send test message
        if (string.IsNullOrWhiteSpace(settings.TelegramChatId))
        {
            return new TelegramTestResult(true, $"Bot @{botUsername} verified successfully! (Enter a Chat ID to test sending messages)", botUsername);
        }

        var (targetChatId, threadId) = ResolveDestination(settings, NoteType.Note);
        string testMessage = $"🔔 <b>Stopwatch Overlay</b>\nTelegram integration test successful!\n<i>{DateTime.Now:yyyy-MM-dd HH:mm:ss}</i>";

        var sendResult = await SendTelegramMessageAsync(
            token,
            targetChatId,
            testMessage,
            threadId,
            client);

        if (sendResult.Success)
        {
            string targetInfo = threadId.HasValue
                ? $"chat {targetChatId} (topic {threadId})"
                : $"chat {targetChatId}";
            return new TelegramTestResult(true, $"Connected as @{botUsername}! Test message sent to {targetInfo}.", botUsername);
        }
        else
        {
            return new TelegramTestResult(false, $"Bot @{botUsername} verified, but test message failed: {sendResult.ErrorMessage}", botUsername);
        }
    }

    public static void DispatchNoteInBackground(
        AppSettings settings,
        NoteType type,
        string text,
        DateTime? timestamp = null)
        => TryDispatchNoteInBackground(settings, type, text, timestamp);

    internal static bool TryDispatchNoteInBackground(AppSettings settings, NoteType type, string text, DateTime? timestamp)
    {
        if (settings == null || !settings.TelegramEnabled ||
            string.IsNullOrWhiteSpace(settings.TelegramBotToken) ||
            string.IsNullOrWhiteSpace(settings.TelegramChatId))
        {
            return false;
        }

        DateTime time = timestamp ?? DateTime.Now;
        // 1. Enqueue to persistent disk outbox FIRST so offline notes are never lost
        settings = SnapshotTelegramSettings(settings);
        var destination = ResolveDestination(settings, type);
        TelegramOutboxStore.Enqueue(type, text, time, out bool persisted, GetBotIdentity(settings), GetTodoVaultKey(settings), destination.targetChatId, destination.messageThreadId);
        if (!persisted) return false;

        // 2. Trigger asynchronous outbox flush
        Task.Run(async () =>
        {
            try
            {
                await FlushOutboxAsync(settings, scopedOnly: true);
            }
            catch (Exception ex)
            {
                CrashLogger.LogRecoverable(ex, "TelegramNotesSync.DispatchNoteInBackground");
            }
        });
        return true;
    }

    private static readonly System.Threading.SemaphoreSlim FlushGate = new(1, 1);
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, TelegramSyncResult> DeliveredThisSession = new();
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, string> DeliveredContentThisSession = new();

    public static async Task<(int SentCount, int RemainingCount, string? LastError)> FlushOutboxAsync(
        AppSettings settings,
        HttpClient? httpClient = null,
        bool scopedOnly = false)
    {
        if (settings == null) throw new ArgumentNullException(nameof(settings));
        settings = SnapshotTelegramSettings(settings);
        if (!settings.TelegramEnabled ||
            string.IsNullOrWhiteSpace(settings.TelegramBotToken) ||
            string.IsNullOrWhiteSpace(settings.TelegramChatId))
        {
            return (0, TelegramOutboxStore.PendingCount, "Telegram is disabled or not configured.");
        }

        if (!await FlushGate.WaitAsync(0).ConfigureAwait(false))
        {
            return (0, TelegramOutboxStore.PendingCount, "A flush is already in progress.");
        }

        try
        {
            string bot = GetBotIdentity(settings), vault = GetTodoVaultKey(settings);
            var entries = TelegramOutboxStore.GetAll().Where(e =>
                (e.BotIdentity == null ? !scopedOnly : e.BotIdentity == bot && e.VaultKey == vault) &&
                !(e.NoteType == NoteType.Todo && TelegramOutboxStore.IsDeletedTodo(bot, vault, e.Text, e.Timestamp)))
                .OrderBy(e => e.Timestamp).ToList();
            if (entries.Count == 0)
            {
                return (0, TelegramOutboxStore.PendingCount, null);
            }

            int sentCount = 0;
            string? lastError = null;

            foreach (var entry in entries)
            {
                // Verify entry is still in outbox in case it was modified or removed
                if (!TelegramOutboxStore.GetAll().Any(e => e.Id == entry.Id))
                    continue;

                var deliverySettings = SnapshotTelegramSettings(settings);
                if (!string.IsNullOrWhiteSpace(entry.ChatId))
                {
                    deliverySettings.TelegramChatId = entry.ChatId;
                    deliverySettings.TelegramTodosTopicId = deliverySettings.TelegramNotesTopicId = deliverySettings.TelegramRemindersTopicId = entry.MessageThreadId?.ToString() ?? "";
                }
                NoteEntry? latestTodo = null;
                DateTime? dueAt = null;
                if (entry.NoteType == NoteType.Todo && !string.IsNullOrWhiteSpace(settings.ObsidianVaultFolder))
                {
                    var identity = new TelegramSentNoteRecord(NoteType.Todo, entry.Text, entry.Timestamp.ToString("yyyy-MM-dd HH:mm"), DateTime.UtcNow, VaultKey: vault);
                    var matches = ObsidianNotesSync.LoadAllNotes(settings.ObsidianVaultFolder, settings.NotesSubfolder).Where(item => MatchesTodo(identity, item)).ToArray();
                    if (matches.Length == 1) { latestTodo = matches[0]; dueAt = GetTodoDueAt(settings, latestTodo); }
                }
                TelegramSyncResult result;
                string? deliveredHash = entry.DeliveredContentHash;
                if (entry.DeliveredMessageId.HasValue)
                    result = new(true, null, entry.DeliveredMessageId, entry.DeliveredChatId);
                else if (DeliveredThisSession.TryGetValue(entry.Id, out result!))
                    deliveredHash = DeliveredContentThisSession.GetValueOrDefault(entry.Id);
                else
                {
                    result = await SendNoteAsync(deliverySettings, entry.NoteType, latestTodo?.Text ?? entry.Text, entry.Timestamp, httpClient, dueAt).ConfigureAwait(false);
                    if (result.Success && entry.NoteType == NoteType.Todo) deliveredHash = TodoContentHash(latestTodo?.Text ?? entry.Text, dueAt);
                }

                if (result.Success)
                {
                    DeliveredThisSession[entry.Id] = result;
                    if (deliveredHash != null) DeliveredContentThisSession[entry.Id] = deliveredHash;
                    // Retain delivery information before removing anything, so receipt failures never cause a resend.
                    bool retained = TelegramOutboxStore.Update(entry with { DeliveredMessageId = result.MessageId, DeliveredChatId = result.ChatId, DeliveredContentHash = deliveredHash });
                    bool receipt = retained && TelegramOutboxStore.MarkSent(entry.NoteType, entry.Text, entry.Timestamp, result.MessageId,
                        result.ChatId ?? ResolveDestination(deliverySettings, entry.NoteType).targetChatId, bot, vault,
                        contentHash: deliveredHash);
                    if (!receipt)
                    {
                        lastError = "Message sent, but its receipt could not be saved. It will retry saving without sending again.";
                        break;
                    }
                    if (!TelegramOutboxStore.Remove(entry.Id))
                    {
                        lastError = "Message sent, but the outbox could not be updated.";
                        break;
                    }
                    DeliveredThisSession.TryRemove(entry.Id, out _);
                    DeliveredContentThisSession.TryRemove(entry.Id, out _);
                    sentCount++;
                }
                else
                {
                    lastError = result.ErrorMessage;
                    TelegramOutboxStore.Update(entry with
                    {
                        RetryCount = entry.RetryCount + 1,
                        LastAttemptUtc = DateTime.UtcNow,
                        LastError = result.ErrorMessage
                    });

                    // If error is network or timeout related, stop the batch to prevent churn while offline
                    break;
                }
            }

            return (sentCount, TelegramOutboxStore.PendingCount, lastError);
        }
        finally
        {
            FlushGate.Release();
        }
    }

    public static List<NoteEntry> GetUnsentVaultNotes(AppSettings settings, int lookbackDays = 3)
    {
        if (settings == null || string.IsNullOrWhiteSpace(settings.ObsidianVaultFolder))
            return [];

        var allNotes = ObsidianNotesSync.LoadAllNotes(settings.ObsidianVaultFolder, settings.NotesSubfolder);
        DateTime cutoff = DateTime.Now.Date.AddDays(-Math.Abs(lookbackDays));
        var outboxEntries = TelegramOutboxStore.GetAll();
        string bot = GetBotIdentity(settings), vault = GetTodoVaultKey(settings);

        var unsent = new List<NoteEntry>();
        foreach (var note in allNotes.Where(n => n.Timestamp >= cutoff).OrderBy(n => n.Timestamp))
        {
            if (note.Type == NoteType.Todo)
            {
                bool queuedTodo = outboxEntries.Any(e => e.NoteType == NoteType.Todo &&
                    ((e.BotIdentity == bot && e.VaultKey == vault) || (e.BotIdentity == null && e.VaultKey == null)) &&
                    MatchesTodo(new TelegramSentNoteRecord(NoteType.Todo, e.Text, e.Timestamp.ToString("yyyy-MM-dd HH:mm"), DateTime.UtcNow, VaultKey: vault), note));
                if (!queuedTodo && !TelegramOutboxStore.IsTodoSent(bot, vault, note)) unsent.Add(note);
                continue;
            }
            string minute = note.Timestamp.ToString("yyyy-MM-dd HH:mm");
            bool inOutbox = outboxEntries.Any(e =>
                e.NoteType == note.Type &&
                string.Equals(e.Text.Trim(), note.Text.Trim(), StringComparison.Ordinal) &&
                (e.Timestamp.ToString("yyyy-MM-dd HH:mm") == minute ||
                 Math.Abs((e.Timestamp - note.Timestamp).TotalSeconds) < 90));

            if (inOutbox) continue;

            if (TelegramOutboxStore.IsSent(note.Type, note.Text, note.Timestamp)) continue;

            unsent.Add(note);
        }

        return unsent;
    }

    public static int QueueVaultNotes(IEnumerable<NoteEntry> notes)
    {
        int queuedCount = 0;
        foreach (var note in notes)
        {
            var entry = TelegramOutboxStore.Enqueue(note.Type, note.Text, note.Timestamp);
            if (entry.RetryCount == 0)
            {
                queuedCount++;
            }
        }
        return queuedCount;
    }

    public static int ScanAndQueueRecentVaultNotes(AppSettings settings, int lookbackDays = 3)
    {
        var unsent = GetUnsentVaultNotes(settings, lookbackDays);
        return QueueVaultNotes(unsent);
    }
}
