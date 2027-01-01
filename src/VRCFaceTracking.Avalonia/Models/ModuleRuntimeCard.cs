#nullable enable

using System.ComponentModel;

namespace VRCFaceTracking.Avalonia.Models;

/// <summary>
/// Runtime view of an initialized module hosted by <see cref="Services.Modules.OrderedLibManagerBase"/>.
/// Extends Core's <see cref="ModuleMetadataInternal"/> with capability flags, head-tracking toggle,
/// and placeholder state so the UI can expose live per-module eye/face/head/active controls.
/// </summary>
public sealed class ModuleRuntimeCard : ModuleMetadataInternal, INotifyPropertyChanged
{
    private PropertyChangedEventHandler? _extraPropertyChanged;
    private bool _usingHead = true;

    event PropertyChangedEventHandler? INotifyPropertyChanged.PropertyChanged
    {
        add
        {
            base.PropertyChanged += value;
            _extraPropertyChanged += value;
        }
        remove
        {
            base.PropertyChanged -= value;
            _extraPropertyChanged -= value;
        }
    }

    public bool IsPlaceholder { get; init; }
    public bool IsModule => !IsPlaceholder;

    public string ModuleKey { get; init; } = string.Empty;

    /// <summary>Whether the module initialized eye tracking in this session.</summary>
    public bool SupportsEye { get; init; }

    /// <summary>Whether the module initialized expression/face tracking in this session.</summary>
    public bool SupportsExpression { get; init; }

    /// <summary>Whether head pose updates can be gated for this module (desktop sandbox host).</summary>
    public bool SupportsHead { get; init; }

    public bool HasStaticImages => StaticImages is { Count: > 0 };
    public bool HasNoStaticImages => !HasStaticImages;

    public bool UsingHead
    {
        get => _usingHead;
        set
        {
            if (_usingHead == value)
            {
                return;
            }

            _usingHead = value;
            _extraPropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(UsingHead)));
        }
    }
}
