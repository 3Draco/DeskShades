// Ab .NET 10 enthaelt Windows Forms wieder die alten Typen MenuItem/ContextMenu.
// Durch die impliziten Usings beider UI-Frameworks waeren sie mehrdeutig – gemeint ist immer WPF.
global using ContextMenu = System.Windows.Controls.ContextMenu;
global using MenuItem = System.Windows.Controls.MenuItem;
