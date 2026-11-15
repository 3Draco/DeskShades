using DeskShades.Services;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Button = System.Windows.Controls.Button;
using Clipboard = System.Windows.Clipboard;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace DeskShades.Views
{
    /// <summary>
    /// Meldungs- und Rückfragedialog im Stil der App – Ersatz für MessageBox.Show.
    /// Esc und der Schließen-Knopf liefern dasselbe Ergebnis wie "Abbrechen", sonst "Nein", sonst "OK".
    /// Strg+C kopiert Titel und Text (wie beim Windows-Meldungsfenster).
    /// </summary>
    public partial class MessageDialog : ThemedDialog
    {
        private MessageBoxResult _result;
        private Button? _defaultButton;

        private MessageDialog(string text, string caption, MessageBoxButton buttons, MessageBoxImage image)
        {
            InitializeComponent();
            Title = caption;
            MessageText.Text = text;
            ApplyIcon(image);
            CreateButtons(buttons);

            Loaded += (_, _) =>
            {
                _defaultButton?.Focus();
                PlaySound(image);
            };
            PreviewKeyDown += OnPreviewKeyDown;
        }

        /// <summary>Zeigt den Dialog modal über <paramref name="owner"/> (oder mittig auf dem Bildschirm).</summary>
        public static MessageBoxResult Show(Window? owner, string text, string caption,
            MessageBoxButton buttons = MessageBoxButton.OK, MessageBoxImage image = MessageBoxImage.None)
        {
            var dialog = new MessageDialog(text, caption, buttons, image);
            if (owner != null && owner.IsVisible)
                dialog.Owner = owner;
            else
                dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;

            dialog.ShowDialog();
            return dialog._result;
        }

        private void CreateButtons(MessageBoxButton buttons)
        {
            var loc = LocalizationService.Instance;
            (string Key, MessageBoxResult Result)[] defs = buttons switch
            {
                MessageBoxButton.OKCancel => [("Dialog_OK", MessageBoxResult.OK), ("Dialog_Cancel", MessageBoxResult.Cancel)],
                MessageBoxButton.YesNo => [("Dialog_Yes", MessageBoxResult.Yes), ("Dialog_No", MessageBoxResult.No)],
                MessageBoxButton.YesNoCancel => [("Dialog_Yes", MessageBoxResult.Yes), ("Dialog_No", MessageBoxResult.No), ("Dialog_Cancel", MessageBoxResult.Cancel)],
                _ => [("Dialog_OK", MessageBoxResult.OK)],
            };

            // Ergebnis bei Esc/Schließen: Abbrechen, sonst Nein, sonst OK
            _result = defs.Any(d => d.Result == MessageBoxResult.Cancel) ? MessageBoxResult.Cancel
                    : defs.Any(d => d.Result == MessageBoxResult.No) ? MessageBoxResult.No
                    : MessageBoxResult.OK;

            for (int i = 0; i < defs.Length; i++)
            {
                var (key, result) = defs[i];
                var button = new Button
                {
                    Content = loc.Get(key),
                    MinWidth = 90,
                    Height = 32,
                    Margin = new Thickness(i == 0 ? 0 : 10, 0, 0, 0),
                    IsDefault = i == 0,
                };
                button.SetResourceReference(StyleProperty, i == 0 ? "DsButtonPrimary" : "DsButtonSecondary");
                button.Click += (_, _) =>
                {
                    _result = result;
                    DialogResult = true;
                };
                if (i == 0) _defaultButton = button;
                ButtonPanel.Children.Add(button);
            }
        }

        private void ApplyIcon(MessageBoxImage image)
        {
            // Segoe-Fluent-Icons-Glyphen: ErrorBadge, Warning, Info, Help
            (string Glyph, string BrushKey)? icon = image switch
            {
                MessageBoxImage.Error => ("", "DsAccentBrush"),
                MessageBoxImage.Warning => ("", "DsWarningBrush"),
                MessageBoxImage.Information => ("", "DsTextSecondaryBrush"),
                MessageBoxImage.Question => ("", "DsTextSecondaryBrush"),
                _ => null,
            };
            if (icon == null) return;

            IconGlyph.Text = icon.Value.Glyph;
            IconGlyph.SetResourceReference(TextBlock.ForegroundProperty, icon.Value.BrushKey);
            IconBox.SetResourceReference(Border.BorderBrushProperty, icon.Value.BrushKey);
            IconBox.SetResourceReference(Border.BackgroundProperty, "DsInsetBrush");
            IconBox.Visibility = Visibility.Visible;
        }

        private static void PlaySound(MessageBoxImage image)
        {
            switch (image)
            {
                case MessageBoxImage.Error: SystemSounds.Hand.Play(); break;
                case MessageBoxImage.Warning: SystemSounds.Exclamation.Play(); break;
                case MessageBoxImage.Information: SystemSounds.Asterisk.Play(); break;
                case MessageBoxImage.Question: SystemSounds.Question.Play(); break;
            }
        }

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            // Esc selbst behandeln statt IsCancel: _result steht bereits auf dem Abbruch-Ergebnis
            if (e.Key == Key.Escape)
            {
                Close();
                e.Handled = true;
            }
            else if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control)
            {
                try
                {
                    Clipboard.SetText($"{Title}{Environment.NewLine}{Environment.NewLine}{MessageText.Text}");
                }
                catch (System.Runtime.InteropServices.ExternalException)
                {
                    // Zwischenablage gerade von einem anderen Programm gesperrt – Kopieren ist nur Komfort
                }
                e.Handled = true;
            }
        }
    }
}
