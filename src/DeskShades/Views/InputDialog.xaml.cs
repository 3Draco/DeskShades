using System.Windows;

namespace DeskShades.Views
{
    public partial class InputDialog : ThemedDialog
    {
        public string TitleText { get; set; }
        public string PromptText { get; set; }
        public string Answer { get; set; }

        public InputDialog(string title, string prompt, string defaultAnswer = "")
        {
            TitleText = title;
            PromptText = prompt;
            Answer = defaultAnswer;
            DataContext = this;
            InitializeComponent();

            // Fokus erst setzen, wenn das Fenster sichtbar ist – im Konstruktor greift er nicht
            Loaded += (_, _) =>
            {
                InputTextBox.Focus();
                InputTextBox.SelectAll();
            };
        }

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = true;
        }
    }
}
