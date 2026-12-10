using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using JLNotes.Services;

namespace JLNotes.Views;

/// <summary>Settings face of a project rename: picks the new name, or the project to move
/// the notes into. MainViewModel.RenameProject does it once this closes with OK.</summary>
public partial class RenameProjectWindow : Window
{
    private readonly ProjectCatalog _projects;
    private readonly string _from;

    /// <summary>The project the notes go to: a new name, another project's, or "" for no
    /// project. An empty box keeps the name as it is.</summary>
    public string Target => NameBox.Text.Trim().Length == 0 ? _from : ProjectCatalog.FromChoice(NameBox.Text);

    /// <param name="projects">The list the other projects are picked from.</param>
    /// <param name="from">The project being renamed.</param>
    /// <param name="startWith">What the name box starts with.</param>
    public RenameProjectWindow(ProjectCatalog projects, string from, string heading, string lead, string action,
        string startWith)
    {
        _projects = projects;
        _from = from;
        InitializeComponent();

        Title = heading;
        HeadingText.Text = heading;
        LeadText.Text = lead;
        GoButton.Content = action;
        // The split pane picker's list ("No project" first), without this project.
        ProjectChoices.ItemsSource = projects.PickerChoices.Where(p => !ProjectCatalog.Same(p, from)).ToList();
        NameBox.Text = startWith;
        NameBox.SelectAll();
        NameBox.Focus();
        ShowWhatHappens();
    }

    /// <summary>Says what OK would do, and offers it only if it changes something. The button
    /// keeps its place while hidden, so Cancel never moves under the mouse.</summary>
    private bool ShowWhatHappens()
    {
        var (text, can) = _projects.DescribeRename(_from, Target);
        WhatHappensText.Text = text;
        GoButton.Visibility = can ? Visibility.Visible : Visibility.Hidden;
        return can;
    }

    private void NameBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        // A name typed over a pick is no longer that pick.
        if (ProjectChoices.SelectedItem is string picked && picked != NameBox.Text)
            ProjectChoices.SelectedItem = null;
        ShowWhatHappens();
    }

    private void ProjectChoices_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ProjectChoices.SelectedItem is string picked)
            NameBox.Text = picked;
    }

    private void Go_Click(object sender, RoutedEventArgs e)
    {
        if (ShowWhatHappens())
            DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
            DialogResult = false;
        else if (e.Key == Key.Enter && ShowWhatHappens())
            DialogResult = true;
    }
}
