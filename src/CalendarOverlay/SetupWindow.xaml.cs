using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using CalendarOverlay.Calendar;
using Microsoft.Win32;

namespace CalendarOverlay;

/// <summary>
/// First-run setup guide. Opens on its own when there's no client file or no sign-in yet, and from the overlay
/// ("setup needed"), Settings → Account and Settings → About. Steps can be visited in any order; numbers turn into
/// check marks as they're done.
/// </summary>
public partial class SetupWindow : Window
{
    private const string ProjectUrl = "https://console.cloud.google.com/auth/overview/personal";
    private const string ApiUrl = "https://console.cloud.google.com/apis/library/calendar-json.googleapis.com";
    private const string ClientsUrl = "https://console.cloud.google.com/auth/clients";

    private const int ClientIndex = 3, SignInIndex = 4, DoneIndex = 5;
    private static readonly string[] StepNames =
        ["Welcome", "Create a project", "Turn on the Calendar API", "Add a sign-in client", "Sign in", "Done"];
    private static readonly string[] PageTitles =
        ["Set up Calendar Overlay", "Create a project", "Turn on the Calendar API", "Add a sign-in client", "Sign in", "You're all set"];

    private readonly ISettingsHost _host;
    private readonly StackPanel[] _steps;
    private readonly List<(Border Badge, TextBlock Mark)> _badges = [];
    private int _furthest;         // the furthest step opened; the reading steps before it count as done
    private bool _signInAttempted; // show the troubleshooting hint only after a try
    private bool _clientMessage;   // ClientStatus shows the result of choosing a file; keep it

    /// <summary>"Open Settings" on the last step.</summary>
    public event Action? OpenSettingsRequested;

    internal SetupWindow(ISettingsHost host)
    {
        _host = host;
        InitializeComponent();
        Height = Math.Min(Height, SystemParameters.WorkArea.Height - 48);

        _steps = [WelcomeStep, ProjectStep, ApiStep, ClientStep, SignInStep, DoneStep];
        for (var i = 0; i < StepNames.Length; i++)
            Nav.Items.Add(NavItem(i));

        Nav.SelectionChanged += (_, _) => ShowStep(Nav.SelectedIndex);
        BackButton.Click += (_, _) => Nav.SelectedIndex = Math.Max(0, Nav.SelectedIndex - 1);
        NextButton.Click += (_, _) =>
        {
            if (Nav.SelectedIndex >= DoneIndex) Close();
            else Nav.SelectedIndex++;
        };

        OpenProjectButton.Click += (_, _) => OverlayWindow.OpenUrl(ProjectUrl);
        OpenApiButton.Click += (_, _) => OverlayWindow.OpenUrl(ApiUrl);
        OpenClientsButton.Click += (_, _) => OverlayWindow.OpenUrl(ClientsUrl);
        ChooseFileButton.Click += (_, _) => ChooseClientFile();
        SignInButton.Click += (_, _) =>
        {
            _signInAttempted = true;
            _host.SignIn(); // while one is waiting on the browser, this starts it over
        };
        SignOutButton.Click += (_, _) =>
        {
            _signInAttempted = false;
            _host.SignOut();
        };
        OpenSettingsButton.Click += (_, _) => OpenSettingsRequested?.Invoke();

        _host.StateChanged += OnHostStateChanged;
        Closed += (_, _) => _host.StateChanged -= OnHostStateChanged;

        // Start where the user is: from the top, or at sign-in if the client file is already there.
        Nav.SelectedIndex = HasClientFile && !_host.IsSignedIn ? SignInIndex : 0;
        Refresh();
    }

    private static bool HasClientFile => GoogleCalendarSource.FindCredentialsFile() is not null;

    // ---------------------------------------------------------------- steps

    private ListBoxItem NavItem(int index)
    {
        var mark = new TextBlock
        {
            Text = (index + 1).ToString(),
            FontSize = 12,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var badge = new Border
        {
            Width = 22,
            Height = 22,
            CornerRadius = new CornerRadius(11),
            BorderThickness = new Thickness(1.5),
            Margin = new Thickness(0, 0, 12, 0),
            Child = mark,
        };
        _badges.Add((badge, mark));

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(badge);
        row.Children.Add(new TextBlock { Text = StepNames[index], FontSize = 14, VerticalAlignment = VerticalAlignment.Center });
        var item = new ListBoxItem { Content = row };
        AutomationProperties.SetName(item, $"Step {index + 1}: {StepNames[index]}");
        return item;
    }

    private bool IsDone(int index) => index switch
    {
        ClientIndex => HasClientFile,
        SignInIndex => _host.IsSignedIn,
        DoneIndex => false,
        _ => index < _furthest,
    };

    private void ShowStep(int index)
    {
        if (index < 0) return;
        _furthest = Math.Max(_furthest, index);
        for (var i = 0; i < _steps.Length; i++)
            _steps[i].Visibility = i == index ? Visibility.Visible : Visibility.Collapsed;
        PageTitle.Text = PageTitles[index];
        PageScroller.ScrollToTop();

        BackButton.Visibility = index == 0 ? Visibility.Collapsed : Visibility.Visible;
        NextButton.Content = index == 0 ? "Get started" : index == DoneIndex ? "Close" : "Next";
        Refresh();
    }

    /// <summary>Badges, the client and sign-in status lines, and the last step's wording.</summary>
    private void Refresh()
    {
        for (var i = 0; i < _badges.Count; i++)
            UpdateBadge(i);

        if (HasClientFile && !_clientMessage)
            ClientStatus.Text = "Added. To replace it, choose another file.";

        var signingIn = _host.IsSigningIn;
        SignInButton.Visibility = _host.IsSignedIn ? Visibility.Collapsed : Visibility.Visible;
        SignInButton.IsEnabled = HasClientFile;
        // A closed browser tab would otherwise leave the sign-in waiting for minutes; this starts it over.
        SignInButton.Content = signingIn ? "Restart sign-in" : "Sign in with Google";
        SignOutButton.Visibility = _host.IsSignedIn ? Visibility.Visible : Visibility.Collapsed;
        SignInStatus.Text = !HasClientFile ? "Add the client file first (step 4)."
            : signingIn ? "Waiting for you to finish in your browser. Closed it? Restart sign-in."
            : _host.AccountStatus;
        SignInHint.Visibility = _signInAttempted && !signingIn && !_host.IsSignedIn ? Visibility.Visible : Visibility.Collapsed;

        DoneText.Text = _host.IsSignedIn
            ? "Your next event is on the taskbar now. A few things to know:"
            : "Once you've signed in (step 5), your next event shows up on the taskbar. A few things to know:";
    }

    /// <summary>A step's number, or a check mark on an accent circle once it's done.</summary>
    private void UpdateBadge(int i)
    {
        var (badge, mark) = _badges[i];
        var done = IsDone(i);
        mark.Text = done ? CheckGlyph : (i + 1).ToString();
        if (done) mark.FontFamily = IconFont;
        else mark.ClearValue(TextBlock.FontFamilyProperty);
        badge.SetResourceReference(Border.BorderBrushProperty, done ? "AccentFillColorDefaultBrush" : "TextFillColorSecondaryBrush");
        if (done)
        {
            badge.SetResourceReference(Border.BackgroundProperty, "AccentFillColorDefaultBrush");
            mark.SetResourceReference(TextBlock.ForegroundProperty, "TextOnAccentFillColorPrimaryBrush");
        }
        else
        {
            badge.ClearValue(Border.BackgroundProperty);
            mark.ClearValue(TextBlock.ForegroundProperty);
        }
    }

    private const string CheckGlyph = "";
    private static readonly System.Windows.Media.FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    private void OnHostStateChanged()
    {
        var justSignedIn = _signInAttempted && _host.IsSignedIn && Nav.SelectedIndex == SignInIndex;
        Refresh();
        if (justSignedIn) Nav.SelectedIndex = DoneIndex;
    }

    // ---------------------------------------------------------------- client file

    private void ChooseClientFile()
    {
        var downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        var dialog = new OpenFileDialog
        {
            Title = "Choose the client file you downloaded",
            Filter = "Google client file (*.json)|*.json|All files (*.*)|*.*",
            InitialDirectory = Directory.Exists(downloads) ? downloads : "",
        };
        if (dialog.ShowDialog(this) != true) return;

        var problem = CredentialsFile.Import(dialog.FileName, out var newClient);
        _clientMessage = true;
        ClientStatus.Text = problem ?? "Added. You can delete the downloaded copy.";
        if (problem is null) _host.ClientFileChanged(newClient);
        Refresh();
        if (problem is null) Nav.SelectedIndex = SignInIndex;
    }
}
