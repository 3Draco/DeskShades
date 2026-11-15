using System.Windows;
using DeskShades.Models;
using DeskShades.Services;

namespace DeskShades.Views
{
    public partial class GlobalSettingsWindow
    {
        private void RefreshSnapshotsList()
        {
            if (SnapshotsListBox != null)
            {
                SnapshotsListBox.ItemsSource = null;
                SnapshotsListBox.ItemsSource = SnapshotService.GetManualSnapshots();
            }

            if (BackupsListBox != null)
            {
                BackupsListBox.ItemsSource = null;
                BackupsListBox.ItemsSource = SnapshotService.GetAutoBackups();
            }
        }

        private void CreateSnapshot_Click(object sender, RoutedEventArgs e)
        {
            var defaultName = LocalizationService.Instance.Format("Snapshots_DefaultName", DateTime.Now.ToString("g"));
            var inputDialog = new InputDialog(LocalizationService.Instance.Get("Snapshots_CreateTitle"), LocalizationService.Instance.Get("Snapshots_PromptName"), defaultName) { Owner = this };
            if (inputDialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(inputDialog.Answer))
            {
                SnapshotService.CreateSnapshot(inputDialog.Answer.Trim(), Settings);
                RefreshSnapshotsList();
                MessageDialog.Show(this, LocalizationService.Instance.Format("Snapshots_SuccessCreatedNamed", inputDialog.Answer.Trim()), "DeskShades", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private void RestoreSnapshot_Click(object sender, RoutedEventArgs e)
        {
            if (SnapshotsListBox?.SelectedItem is not SnapshotInfoModel snapshot)
            {
                MessageDialog.Show(this, LocalizationService.Instance.Get("Snapshots_SelectFirst"), "DeskShades", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var confirm = MessageDialog.Show(this, LocalizationService.Instance.Format("Snapshots_ConfirmRestore", snapshot.Name), LocalizationService.Instance.Get("Snapshots_RestoreTitle"), MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (confirm == MessageBoxResult.Yes)
            {
                var restored = SnapshotService.RestoreSnapshot(snapshot.FilePath);
                if (restored != null && _app != null)
                {
                    _keepChanges = true; // neue Konfiguration aktiv - nichts mehr zurücksetzen
                    _app.ReplaceSettingsAndReload(restored);
                    MessageDialog.Show(this, LocalizationService.Instance.Format("Snapshots_RestoredNamed", snapshot.Name), "DeskShades", MessageBoxButton.OK, MessageBoxImage.Information);
                    Close();
                }
                else
                {
                    MessageDialog.Show(this, LocalizationService.Instance.Get("Snapshots_RestoreFailed"), "DeskShades", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void DeleteSnapshot_Click(object sender, RoutedEventArgs e)
        {
            if (SnapshotsListBox?.SelectedItem is not SnapshotInfoModel snapshot)
            {
                MessageDialog.Show(this, LocalizationService.Instance.Get("Snapshots_SelectFirst"), "DeskShades", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var confirm = MessageDialog.Show(this, LocalizationService.Instance.Format("Snapshots_ConfirmDeleteNamed", snapshot.Name), LocalizationService.Instance.Get("Snapshots_DeleteTitle"), MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (confirm == MessageBoxResult.Yes)
            {
                SnapshotService.DeleteSnapshot(snapshot.FilePath);
                RefreshSnapshotsList();
            }
        }

        private void RestoreBackup_Click(object sender, RoutedEventArgs e)
        {
            if (BackupsListBox?.SelectedItem is not SnapshotInfoModel backup)
            {
                MessageDialog.Show(this, LocalizationService.Instance.Get("Backup_SelectFirst"), "DeskShades", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var confirm = MessageDialog.Show(this, LocalizationService.Instance.Format("Backup_ConfirmRestore", backup.CreatedAt.ToString("g")), LocalizationService.Instance.Get("Backup_RestoreTitle"), MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (confirm == MessageBoxResult.Yes)
            {
                var restored = SnapshotService.RestoreSnapshot(backup.FilePath);
                if (restored != null && _app != null)
                {
                    _keepChanges = true; // neue Konfiguration aktiv - nichts mehr zurücksetzen
                    _app.ReplaceSettingsAndReload(restored);
                    MessageDialog.Show(this, LocalizationService.Instance.Get("Backup_Restored"), "DeskShades", MessageBoxButton.OK, MessageBoxImage.Information);
                    Close();
                }
                else
                {
                    MessageDialog.Show(this, LocalizationService.Instance.Get("Backup_RestoreFailed"), "DeskShades", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }
    }
}
