using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace StalkerGamma.Gui.Services;

public enum AlertSeverity
{
    Info,
    Success,
    Warning,
    Danger,
}

/// <summary>A button on an alert.</summary>
/// <param name="Primary">Styled as the alert's main action.</param>
public sealed record AlertAction(string Label, Action Run, bool Primary = false);

/// <summary>A message about the app as a whole, shown above every page until it's resolved.</summary>
/// <param name="Id">Stable key: setting an alert with the same id replaces it.</param>
/// <param name="Dismissible">The player may close it.</param>
public sealed record AppAlert(
    string Id,
    AlertSeverity Severity,
    string Title,
    string Message,
    IReadOnlyList<AlertAction> Actions,
    bool Dismissible
);

/// <summary>
/// App-wide alerts (a missing component, an unreadable settings file). Change on the UI thread
/// only: the shell binds to <see cref="Alerts"/>.
/// </summary>
public sealed class AppAlertsService
{
    public ObservableCollection<AppAlert> Alerts { get; } = [];

    /// <summary>Adds <paramref name="alert"/>, or replaces the one with the same id in place.</summary>
    public void Set(AppAlert alert)
    {
        for (var i = 0; i < Alerts.Count; i++)
        {
            if (Alerts[i].Id == alert.Id)
            {
                Alerts[i] = alert;
                return;
            }
        }
        Alerts.Add(alert);
    }

    public void Remove(string id)
    {
        if (Alerts.FirstOrDefault(a => a.Id == id) is { } alert)
        {
            Alerts.Remove(alert);
        }
    }
}
