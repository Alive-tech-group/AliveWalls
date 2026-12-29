namespace AliveWall.Core.Models;

public abstract record LivelyProperty(string Key, string Text, string? Help = null);

public sealed record SliderProperty(
    string Key,
    string Text,
    double Value,
    double Min,
    double Max,
    double Step,
    string? Help = null) : LivelyProperty(Key, Text, Help);

public sealed record ColorProperty(
    string Key,
    string Text,
    string Value,
    string? Help = null) : LivelyProperty(Key, Text, Help);

public sealed record CheckboxProperty(
    string Key,
    string Text,
    bool Value,
    string? Help = null) : LivelyProperty(Key, Text, Help);

public sealed record DropdownProperty(
    string Key,
    string Text,
    int Value,
    IReadOnlyList<string> Items,
    string? Help = null) : LivelyProperty(Key, Text, Help);

public sealed record FolderDropdownProperty(
    string Key,
    string Text,
    string Value,
    string Folder,
    string Filter,
    IReadOnlyList<string> Files,
    string? Help = null) : LivelyProperty(Key, Text, Help);

public sealed record TextboxProperty(
    string Key,
    string Text,
    string Value,
    string? Help = null) : LivelyProperty(Key, Text, Help);

public sealed record ButtonProperty(
    string Key,
    string Text,
    string? Help = null) : LivelyProperty(Key, Text, Help);

public sealed record LabelProperty(
    string Key,
    string Text,
    string? Help = null) : LivelyProperty(Key, Text, Help);
