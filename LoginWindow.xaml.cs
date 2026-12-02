using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using CommunityToolkit.Mvvm.Messaging;
using Sklad_2.Messages;
using Sklad_2.Services;
using Sklad_2.ViewModels;
using Sklad_2.Views.Dialogs;
using Microsoft.UI.Dispatching;
using Windows.UI;

namespace Sklad_2
{
    public sealed partial class LoginWindow : Window
    {
        public LoginViewModel ViewModel { get; }
        private readonly IAuthService _authService;
        private readonly ISettingsService _settingsService;
        private readonly IUpdateService _updateService;
        private readonly IDatabaseMigrationService _migrationService;
        private DispatcherTimer _timer;
        private UpdateInfo _pendingUpdate;
        private UpdateInfo _previousRelease;

        public LoginWindow()
        {
            var serviceProvider = (Application.Current as App).Services;
            ViewModel = serviceProvider.GetRequiredService<LoginViewModel>();
            _authService = serviceProvider.GetRequiredService<IAuthService>();
            _settingsService = serviceProvider.GetRequiredService<ISettingsService>();
            _updateService = serviceProvider.GetRequiredService<IUpdateService>();
            _migrationService = serviceProvider.GetRequiredService<IDatabaseMigrationService>();

            this.InitializeComponent();
            LoginGrid.DataContext = this;
            ExtendsContentIntoTitleBar = true;
            // Bílý obsah + ExtendsContentIntoTitleBar → systémový ✕ byl skoro neviditelný (světlá ikona na bílé).
            ConfigureTitleBarButtons();

            // Set version text
            VersionText.Text = $"Verze: {_updateService.CurrentVersion}";

            // Initialize timer
            _timer = new DispatcherTimer();
            _timer.Interval = TimeSpan.FromSeconds(1);
            _timer.Tick += Timer_Tick;

            // Subscribe to ViewModel events
            ViewModel.RequestPasswordAsync += HandleRequestPasswordAsync;
            ViewModel.RequestFirstAdminAsync += HandleRequestFirstAdminAsync;
            ViewModel.LoginSucceeded += HandleLoginSucceeded;
            ViewModel.LoginFailed += HandleLoginFailed;

            // Subscribe to Unloaded event to stop timer
            this.Closed += LoginWindow_Closed;
        }

        private void ConfigureTitleBarButtons()
        {
            var titleBar = AppWindow.TitleBar;
            titleBar.ButtonBackgroundColor = Colors.Transparent;
            titleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
            titleBar.ButtonForegroundColor = Colors.Black;
            titleBar.ButtonInactiveForegroundColor = Color.FromArgb(255, 128, 128, 128);
            titleBar.ButtonHoverBackgroundColor = Color.FromArgb(24, 0, 0, 0);
            titleBar.ButtonHoverForegroundColor = Colors.Black;
            titleBar.ButtonPressedBackgroundColor = Color.FromArgb(40, 0, 0, 0);
            titleBar.ButtonPressedForegroundColor = Colors.Black;
        }

        private void LoginWindow_Loaded(object sender, RoutedEventArgs e)
        {
            this.DispatcherQueue.TryEnqueue(async () =>
            {
                await _settingsService.LoadSettingsAsync();
                await Task.Delay(100); // Win10 file flush
                // Obnov singleton ViewModely, které drží Settings / odvozené UI
                WeakReferenceMessenger.Default.Send(new SettingsChangedMessage());
                await Task.Delay(200);

                await ViewModel.LoadUsersAsync();
                _timer.Start();
                UpdateDateTime(); // Initial update

                // Check for updates in background
                _ = CheckForUpdatesAsync();
            });
        }

        private void LoginWindow_Closed(object sender, WindowEventArgs args)
        {
            _timer.Stop();
        }

        private void Timer_Tick(object sender, object e)
        {
            UpdateDateTime();
        }

        private void UpdateDateTime()
        {
            DateTextBlock.Text = DateTime.Now.ToString("dd.MM.yyyy");
            TimeTextBlock.Text = DateTime.Now.ToString("HH:mm:ss");
            DayOfWeekTextBlock.Text = DateTime.Now.ToString("dddd");
        }

        private async Task<string> HandleRequestPasswordAsync(string prompt)
        {
            var dialog = new PasswordPromptDialog();
            dialog.SetPromptText(prompt);
            dialog.XamlRoot = this.Content.XamlRoot;

            var result = await dialog.ShowAsync();

            if (result == ContentDialogResult.Primary)
            {
                return dialog.Password;
            }
            return null; // User cancelled
        }

        private async Task<(bool confirmed, string username, string displayName, string password)> HandleRequestFirstAdminAsync(
            string title, string defaultUsername, string defaultDisplayName)
        {
            // Wait for XamlRoot to be available
            int retries = 0;
            while (this.Content?.XamlRoot == null && retries < 20)
            {
                await Task.Delay(50);
                retries++;
            }

            var dialog = new CreateFirstAdminDialog();
            dialog.SetDefaults(defaultUsername, defaultDisplayName);
            dialog.XamlRoot = this.Content.XamlRoot;

            var result = await dialog.ShowAsync();

            if (result == ContentDialogResult.Primary)
            {
                return (true, dialog.Username, dialog.DisplayName, dialog.Password);
            }

            return (false, null, null, null);
        }

        private async void HandleLoginSucceeded()
        {
            try
            {
                Debug.WriteLine($"LoginSucceeded: User = {_authService.CurrentUser?.DisplayName}");

                // Create and show MainWindow (it will handle new day logic itself)
                var mainWindow = new MainWindow();

                // CRITICAL: Set CurrentWindow for FolderPicker and other dialogs to work on Win10
                var app = Application.Current as App;
                app.CurrentWindow = mainWindow;

                // Win11 compatibility - ensure MainWindow is fully activated before closing LoginWindow
                mainWindow.Activate();
                await Task.Delay(500); // Give Win11 time to fully activate the new window

                this.Close();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"LoginWindow: Error during login window switch: {ex.Message}");
                // Ensure window closes even if there's an error
                try
                {
                    this.Close();
                }
                catch { }
            }
        }

        private void HandleLoginFailed()
        {
            // Error is already shown in ViewModel's StatusMessage
            Debug.WriteLine("Login failed");
        }

        private async void UserButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is Models.User user)
            {
                await ViewModel.SelectUserCommand.ExecuteAsync(user);
            }
        }

        // ========== UPDATE / DOWNGRADE MANAGEMENT ==========

        private async Task CheckForUpdatesAsync()
        {
            try
            {
                ShowUpdateStatus("Kontroluji aktualizace...", showProgress: false);
                await Task.Delay(500);

                var updateTask = _updateService.CheckForUpdatesAsync();
                var previousTask = _updateService.GetPreviousReleaseAsync();
                await Task.WhenAll(updateTask, previousTask).ConfigureAwait(true);

                var updateInfo = await updateTask.ConfigureAwait(true);
                _previousRelease = await previousTask.ConfigureAwait(true);

                // Offline / GitHub nedostupný — nesmíme lhát „Máte aktuální verzi“
                if (updateInfo == null)
                {
                    ShowUpdateCheckFailedFooter();
                    return;
                }

                if (updateInfo.IsNewerVersion && !string.IsNullOrEmpty(updateInfo.DownloadUrl))
                {
                    _pendingUpdate = updateInfo;
                    ShowUpdateAvailable(updateInfo);
                    return;
                }

                ShowCurrentVersionFooter();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Update check failed: {ex.Message}");
                ShowUpdateCheckFailedFooter();
            }
        }

        private void ShowUpdateStatus(string message, bool showProgress)
        {
            this.DispatcherQueue.TryEnqueue(() =>
            {
                UpdateStatusPanel.Visibility = Visibility.Visible;
                SetUpdateStatusVisual(message, showGreenCheck: false);
                UpdateProgressBar.Visibility = showProgress ? Visibility.Visible : Visibility.Collapsed;
                UpdateNowButton.Visibility = Visibility.Collapsed;
                ContinueWithoutUpdateButton.Visibility = Visibility.Collapsed;
                DowngradeButton.Visibility = Visibility.Collapsed;
                ReleaseNotesBorder.Visibility = Visibility.Collapsed;
            });
        }

        private void ShowUpdateAvailable(UpdateInfo updateInfo)
        {
            this.DispatcherQueue.TryEnqueue(() =>
            {
                UpdateStatusPanel.Visibility = Visibility.Visible;
                SetUpdateStatusVisual($"📦 Dostupná nová verze: {updateInfo.Version}", showGreenCheck: false);
                UpdateProgressBar.Visibility = Visibility.Collapsed;
                UpdateProgressBar.IsIndeterminate = false;
                UpdateProgressBar.Value = 0;
                UpdateNowButton.Visibility = Visibility.Visible;
                ContinueWithoutUpdateButton.Visibility = Visibility.Visible;
                DowngradeButton.Visibility = _previousRelease != null ? Visibility.Visible : Visibility.Collapsed;
                DowngradeButton.Content = _previousRelease != null
                    ? $"Downgrade na {_previousRelease.Version}"
                    : "Downgrade";

                var notes = FormatReleaseNotes(updateInfo.ReleaseNotes);
                if (!string.IsNullOrWhiteSpace(notes))
                {
                    ReleaseNotesText.Text = notes;
                    ReleaseNotesBorder.Visibility = Visibility.Visible;
                }
                else
                {
                    ReleaseNotesBorder.Visibility = Visibility.Collapsed;
                }
            });
        }

        /// <summary>
        /// Uprostřed: zelená ✔️ + Máte aktuální verzi - Downgrade možný/není možný.
        /// Vpravo tlačítko jen když je downgrade možný.
        /// </summary>
        private void ShowCurrentVersionFooter()
        {
            this.DispatcherQueue.TryEnqueue(ApplyCurrentVersionFooterUi);
        }

        private void ShowUpdateCheckFailedFooter()
        {
            this.DispatcherQueue.TryEnqueue(() =>
            {
                _previousRelease = null;
                UpdateStatusPanel.Visibility = Visibility.Visible;
                SetUpdateStatusVisual(
                    "Nepodařilo se zkontrolovat aktualizace (nejste online?).",
                    showGreenCheck: false);
                UpdateStatusText.Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(
                    Windows.UI.Color.FromArgb(255, 255, 149, 0)); // oranžová upozornění
                UpdateProgressBar.Visibility = Visibility.Collapsed;
                UpdateNowButton.Visibility = Visibility.Collapsed;
                ContinueWithoutUpdateButton.Visibility = Visibility.Collapsed;
                DowngradeButton.Visibility = Visibility.Collapsed;
                ReleaseNotesBorder.Visibility = Visibility.Collapsed;
            });
        }

        private void ApplyCurrentVersionFooterUi()
        {
            var canDowngrade = _previousRelease != null && !string.IsNullOrEmpty(_previousRelease.DownloadUrl);

            UpdateStatusPanel.Visibility = Visibility.Visible;
            SetUpdateStatusVisual(
                canDowngrade
                    ? "Máte aktuální verzi - Downgrade možný."
                    : "Máte aktuální verzi - Downgrade není možný.",
                showGreenCheck: true);
            // Obnovit běžnou barvu textu (po případné chybě kontroly)
            UpdateStatusText.ClearValue(TextBlock.ForegroundProperty);
            UpdateProgressBar.Visibility = Visibility.Collapsed;
            UpdateNowButton.Visibility = Visibility.Collapsed;
            ContinueWithoutUpdateButton.Visibility = Visibility.Collapsed;
            ReleaseNotesBorder.Visibility = Visibility.Collapsed;

            if (canDowngrade)
            {
                DowngradeButton.Visibility = Visibility.Visible;
                DowngradeButton.Content = $"Downgrade na {_previousRelease.Version}";
            }
            else
            {
                DowngradeButton.Visibility = Visibility.Collapsed;
            }
        }

        private void SetUpdateStatusVisual(string message, bool showGreenCheck)
        {
            UpdateStatusIcon.Visibility = showGreenCheck ? Visibility.Visible : Visibility.Collapsed;
            UpdateStatusText.Text = message;
        }

        /// <summary>
        /// Ořízne markdown z GitHub release notes na čitelný krátký changelog (odstrashí nadpisy a odkazy).
        /// </summary>
        private static string FormatReleaseNotes(string rawNotes)
        {
            if (string.IsNullOrWhiteSpace(rawNotes))
                return string.Empty;

            var lines = rawNotes.Replace("\r\n", "\n").Split('\n');
            var output = new System.Text.StringBuilder();

            foreach (var raw in lines)
            {
                var line = raw.TrimEnd();
                if (string.IsNullOrWhiteSpace(line)) continue;

                // Odstranit markdown nadpisy (#, ##, …)
                line = System.Text.RegularExpressions.Regex.Replace(line, @"^\s*#{1,6}\s*", string.Empty);

                // Zachovat odrážky, jinak přidat vlastní
                var trimmed = line.TrimStart();
                if (!(trimmed.StartsWith("-") || trimmed.StartsWith("*") || trimmed.StartsWith("•")))
                {
                    line = "• " + trimmed;
                }
                else
                {
                    // Sjednotit odrážku na • pro lepší čtení
                    line = "• " + trimmed.TrimStart('-', '*', '•').TrimStart();
                }

                // Odstranit markdown bold/italic značky
                line = line.Replace("**", string.Empty).Replace("__", string.Empty);

                output.AppendLine(line);
            }

            return output.ToString().TrimEnd();
        }

        private void HideUpdateStatus()
        {
            this.DispatcherQueue.TryEnqueue(() =>
            {
                ReleaseNotesBorder.Visibility = Visibility.Collapsed;
                UpdateNowButton.Visibility = Visibility.Collapsed;
                ContinueWithoutUpdateButton.Visibility = Visibility.Collapsed;
                ContinueWithoutUpdateButton.Content = "Pokračovat";
                UpdateProgressBar.Visibility = Visibility.Collapsed;

                // Po „Pokračovat“ u update: zpět na řádek aktuální verze + pojistka
                ApplyCurrentVersionFooterUi();
            });
        }

        private async void UpdateNowButton_Click(object sender, RoutedEventArgs e)
        {
            if (_pendingUpdate == null)
                return;

            try
            {
                await RunInstallFlowAsync(_pendingUpdate, isDowngrade: false);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Update download failed: {ex.Message}");
                await ShowInstallErrorDialogAsync("Chyba aktualizace",
                    "Stažení / instalace aktualizace selhala.\n\n" + ex.Message +
                    "\n\nAplikace pokračuje — můžete zkusit znovu nebo Pokračovat bez update.");
                RestoreButtonsAfterFailedInstall();
            }
        }

        private async void DowngradeButton_Click(object sender, RoutedEventArgs e)
        {
            if (_previousRelease == null)
                return;

            try
            {
                var confirm = new ContentDialog
                {
                    Title = $"Vrátit na {_previousRelease.Version}?",
                    Content =
                        $"Nainstaluje se předchozí verze programu {_previousRelease.Version}.\n\n" +
                        "• Databáze a nastavení se NEMĚNÍ (zůstanou beze změny).\n" +
                        "• Po restartu login znovu nabídne novější verzi — tu můžete přeskočit (Pokračovat).\n" +
                        "• Používejte jen když nová verze dělá problém.\n\n" +
                        "Opravdu pokračovat?",
                    PrimaryButtonText = "Ano, vrátit verzi",
                    CloseButtonText = "Zrušit",
                    DefaultButton = ContentDialogButton.Close,
                    XamlRoot = this.Content?.XamlRoot
                };

                var result = await confirm.ShowAsync();
                if (result != ContentDialogResult.Primary)
                    return;

                await RunInstallFlowAsync(_previousRelease, isDowngrade: true);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Downgrade failed: {ex.Message}");
                await ShowInstallErrorDialogAsync("Chyba návratu verze",
                    "Návrat na předchozí verzi selhal.\n\n" + ex.Message +
                    "\n\nAplikace pokračuje. Databáze nebyla změněna.");
                RestoreButtonsAfterFailedInstall();
            }
        }

        private async Task RunInstallFlowAsync(UpdateInfo target, bool isDowngrade)
        {
            UpdateStatusText.Text = isDowngrade
                ? $"Stahuji předchozí verzi {target.Version}..."
                : "Stahuji aktualizaci...";
            UpdateProgressBar.Visibility = Visibility.Visible;
            UpdateProgressBar.IsIndeterminate = true;
            UpdateNowButton.Visibility = Visibility.Collapsed;
            ContinueWithoutUpdateButton.Visibility = Visibility.Collapsed;
            DowngradeButton.Visibility = Visibility.Collapsed;
            ReleaseNotesBorder.Visibility = Visibility.Collapsed;

            var progress = new Progress<int>(percent =>
            {
                this.DispatcherQueue.TryEnqueue(() =>
                {
                    UpdateProgressBar.IsIndeterminate = false;
                    UpdateProgressBar.Value = percent;
                    UpdateStatusText.Text = isDowngrade
                        ? $"Stahuji {target.Version}... {percent}%"
                        : $"Stahuji aktualizaci... {percent}%";
                });
            });

            int? dbSchema = null;
            try
            {
                dbSchema = await _migrationService.GetCurrentSchemaVersionAsync();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"LoginWindow: DB schema read failed (continuing): {ex.Message}");
            }

            var installResult = await _updateService.DownloadAndInstallUpdateAsync(target, progress, dbSchema);

            if (installResult.Success)
            {
                UpdateStatusText.Text = isDowngrade
                    ? $"✓ Verze {target.Version} připravena. Aplikace se restartuje..."
                    : "✓ Aktualizace připravena. Aplikace se nyní restartuje...";
                UpdateProgressBar.Visibility = Visibility.Collapsed;
                await Task.Delay(2000);
                Environment.Exit(0);
                return;
            }

            UpdateProgressBar.Visibility = Visibility.Collapsed;
            UpdateStatusText.Text = installResult.BlockedBySchema
                ? "❌ Návrat verze zablokován (schema DB)"
                : "❌ Chyba při stahování / instalaci";

            await ShowInstallErrorDialogAsync(
                installResult.BlockedBySchema ? "Nelze vrátit verzi" : "Chyba instalace",
                (installResult.ErrorMessage ?? "Neznámá chyba.") +
                "\n\nAplikace pokračuje. Databáze nebyla změněna.");

            RestoreButtonsAfterFailedInstall();
        }

        private void RestoreButtonsAfterFailedInstall()
        {
            ContinueWithoutUpdateButton.Visibility = Visibility.Visible;
            ContinueWithoutUpdateButton.Content = "Pokračovat";
            if (_pendingUpdate != null)
                UpdateNowButton.Visibility = Visibility.Visible;
            if (_previousRelease != null)
            {
                DowngradeButton.Visibility = Visibility.Visible;
                DowngradeButton.Content = $"Downgrade na {_previousRelease.Version}";
            }
        }

        private async Task ShowInstallErrorDialogAsync(string title, string message)
        {
            try
            {
                var xamlRoot = this.Content?.XamlRoot;
                if (xamlRoot == null)
                    return;

                var dialog = new ContentDialog
                {
                    Title = title,
                    Content = message,
                    CloseButtonText = "OK",
                    XamlRoot = xamlRoot
                };
                await dialog.ShowAsync();
            }
            catch (Exception dialogEx)
            {
                Debug.WriteLine($"LoginWindow: error dialog failed: {dialogEx.Message}");
            }
        }

        private void ContinueWithoutUpdateButton_Click(object sender, RoutedEventArgs e)
        {
            HideUpdateStatus();
            _pendingUpdate = null;
        }
    }
}
