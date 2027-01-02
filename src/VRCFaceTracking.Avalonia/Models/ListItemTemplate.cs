#nullable enable

using System;
using CommunityToolkit.Mvvm.ComponentModel;

namespace VRCFaceTracking.Avalonia.Models;

public partial class ListItemTemplate : ObservableObject
{
    public Type ModelType { get; }
    public string IconKey { get; }

    [ObservableProperty]
    private string _label;

    public ListItemTemplate(Type modelType, string iconKey, string label)
    {
        ModelType = modelType;
        IconKey = iconKey;
        _label = label;
    }
}
