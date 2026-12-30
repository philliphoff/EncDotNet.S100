namespace EncDotNet.S100.Viewer.Services.Notifications;

/// <summary>
/// Describes a single action button on a notification. Supplied by callers
/// through <see cref="INotificationBuilder.WithAction"/> or
/// <see cref="INotificationHandle.SetActions"/>.
/// </summary>
/// <param name="Label">The button caption (caller-localized).</param>
/// <param name="Invoke">The callback run when the button is clicked.</param>
/// <param name="IsPrimary">
/// When <see langword="true"/> the button is styled as the primary action.
/// </param>
/// <param name="DismissOnInvoke">
/// When <see langword="true"/> the notification is dismissed immediately after
/// <paramref name="Invoke"/> runs. Defaults to <see langword="true"/>.
/// </param>
/// <param name="Menu">
/// When given, the button opens this menu and <paramref name="Invoke"/> isn't run.
/// </param>
internal sealed record NotificationActionDescriptor(
    string Label,
    Action Invoke,
    bool IsPrimary = false,
    bool DismissOnInvoke = true,
    NotificationActionMenu? Menu = null);

/// <summary>A menu a notification's button opens.</summary>
/// <param name="Header">What the choices are for (caller-localized).</param>
/// <param name="Items">The choices.</param>
internal sealed record NotificationActionMenu(string Header, IReadOnlyList<NotificationActionMenuItem> Items);

/// <summary>A choice in a <see cref="NotificationActionMenu"/>.</summary>
/// <param name="Label">Its caption (caller-localized).</param>
/// <param name="Invoke">The callback run when it's chosen.</param>
/// <param name="DismissOnInvoke">
/// When <see langword="true"/> the notification is dismissed immediately after
/// <paramref name="Invoke"/> runs. Defaults to <see langword="false"/>.
/// </param>
internal sealed record NotificationActionMenuItem(string Label, Action Invoke, bool DismissOnInvoke = false);
