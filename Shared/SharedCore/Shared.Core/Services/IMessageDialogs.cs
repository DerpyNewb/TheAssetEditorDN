namespace Shared.Core.Services
{
    /// <summary>The dialogs code below the UI can show, such as the pack-file layer.</summary>
    public interface IMessageDialogs
    {
        void ShowDialogBox(string message, string title = "Error");
        ShowMessageBoxResult ShowYesNoBox(string message, string title);
        /// <summary>A message with one button per choice: the index of the one picked, or null when the window is closed. The first
        /// is the default and the last answers Escape.</summary>
        int? ShowChoiceBox(string message, string title, IReadOnlyList<string> choices);
        IWaitCursor ShowWaitCursor();
    }
}
