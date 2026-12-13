using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using SagerNet;
using Windows.System;

namespace SFW.Settings;

public sealed partial class RemoteServerDialog : ContentDialog, IDisposable
{
    internal enum Outcome
    {
        None,
        Save,
        Delete,
    }

    private readonly RemoteServer? _previous;
    private readonly string _id;
    private CancellationTokenSource? _pending;
    private bool _hasOpened;

    internal Outcome Action { get; private set; }
    internal RemoteServer? ResultServer { get; private set; }

    internal RemoteServerDialog(RemoteServer? previous)
    {
        _previous = previous;
        _id = previous?.Id ?? Guid.NewGuid().ToString();
        InitializeComponent();
        Title = previous == null ? "New server" : "Edit server";
        NameBox.Text = previous?.Name ?? "";
        UrlBox.Text = previous?.Url ?? "";
        SecretBox.Password = previous?.Secret ?? "";
        if (previous != null) DeleteButton.Visibility = Visibility.Visible;
        Validate(immediate: true);
    }

    private RemoteServer Current() => new(_id, NameBox.Text.Trim(), RemoteServer.NormalizeUrl(UrlBox.Text), SecretBox.Password);

    private void OnOpened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        if (!_hasOpened)
        {
            _hasOpened = true;
            if (_previous == null) UrlBox.Focus(FocusState.Programmatic);
            else NameBox.Focus(FocusState.Programmatic);
        }
    }

    private void OnInputChanged(object sender, TextChangedEventArgs e) => Validate();

    private void OnPasswordChanged(object sender, RoutedEventArgs e) => Validate();

    private void OnFieldKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter || !SaveButton.IsEnabled) return;
        e.Handled = true;
        Save();
    }

    private void OnTestClick(object sender, RoutedEventArgs e) => Validate(immediate: true, requested: true);

    private void OnSaveClick(object sender, RoutedEventArgs e) => Save();

    private void OnDeleteClick(object sender, RoutedEventArgs e)
    {
        Action = Outcome.Delete;
        DialogQueue.Close(this);
    }

    private void OnCancelClick(object sender, RoutedEventArgs e) => DialogQueue.Close(this);

    private void Save()
    {
        if (!SaveButton.IsEnabled) return;
        ResultServer = Current();
        Action = Outcome.Save;
        DialogQueue.Close(this);
    }

    private async void Validate(bool immediate = false, bool requested = false)
    {
        _pending?.Cancel();
        _pending = null;
        var server = Current();
        var valid = server.Url.Length != 0 &&
            (!server.Url.Contains("://") || server.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) &&
            Uri.TryCreate(server.ConnectUrl, UriKind.Absolute, out var uri) &&
            uri.Scheme is "http" or "https" && uri.Host.Length > 0 && uri.UserInfo.Length == 0;
        SaveButton.IsEnabled = valid;
        if (!valid)
        {
            SetStatus(null);
            return;
        }
        if (!requested && _previous != null && _previous.Secret.Length != 0 && _previous.Secret == server.Secret &&
            !string.Equals(_previous.ConnectUrl, server.ConnectUrl, StringComparison.OrdinalIgnoreCase))
        {
            SetStatus(null, canTest: true);
            return;
        }
        using var check = new CancellationTokenSource();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(check.Token);
        _pending = check;
        SetStatus("Checking…", "TextFillColorSecondaryBrush", probing: true);
        try
        {
            if (!immediate) await Task.Delay(300, check.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            await Task.Run(() =>
            {
                using var client = Libbox.NewStandaloneRemoteCommandClient(server.ConnectionOptions)!;
                using var registration = timeout.Token.Register(client.Disconnect);
                try { client.GetStartedAt(); }
                finally { client.Disconnect(); }
            }, timeout.Token);
            if (!check.IsCancellationRequested) SetStatus("Available", "SystemFillColorSuccessBrush", showDot: true, canTest: true);
        }
        catch (Exception error)
        {
            if (!check.IsCancellationRequested)
            {
                SetStatus(timeout.IsCancellationRequested ? "Connection timed out" : error.Message,
                    "SystemFillColorCriticalBrush", showDot: true, canTest: true);
            }
        }
        finally
        {
            if (ReferenceEquals(_pending, check)) _pending = null;
        }
    }

    private void SetStatus(string? text, string? brushKey = null, bool probing = false, bool showDot = false, bool canTest = false)
    {
        StatusRow.Visibility = text != null || canTest ? Visibility.Visible : Visibility.Collapsed;
        ProbeRing.IsActive = probing;
        ProbeRing.Visibility = probing ? Visibility.Visible : Visibility.Collapsed;
        StatusDot.Visibility = showDot ? Visibility.Visible : Visibility.Collapsed;
        StatusText.Text = text ?? "";
        StatusText.Visibility = text != null ? Visibility.Visible : Visibility.Collapsed;
        TestButton.Visibility = canTest ? Visibility.Visible : Visibility.Collapsed;
        if (brushKey != null && Application.Current.Resources.TryGetValue(brushKey, out var resource) && resource is Brush brush)
        {
            StatusText.Foreground = brush;
            if (showDot) StatusDot.Fill = brush;
        }
    }

    public void Dispose()
    {
        _pending?.Cancel();
        _pending = null;
    }
}
