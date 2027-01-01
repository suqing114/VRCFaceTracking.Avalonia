#nullable enable

using System.ComponentModel;
using System.Runtime.CompilerServices;
using Newtonsoft.Json;
using VRCFaceTracking.Core.Models;

namespace VRCFaceTracking.Avalonia.Models;

/// <summary>
/// A tracking module as the front end sees it: upstream metadata plus install state, whether the user
/// enabled it, per-channel tracking preferences (eye/face/head), and its position in the load order.
/// </summary>
public class ModuleEntry : InstallableTrackingModule, INotifyPropertyChanged
{
    private InstallState _installationState;
    private bool _instantiatable = true;
    private bool _enableEye = true;
    private bool _enableExpression = true;
    private bool _enableHead = true;
    private int _order;

    public event PropertyChangedEventHandler? PropertyChanged;

    [JsonIgnore]
    public InstallState InstallationState
    {
        get => _installationState;
        set
        {
            if (SetField(ref _installationState, value))
            {
                OnPropertyChanged(nameof(IsInstalled));
            }
        }
    }

    [JsonIgnore]
    public bool IsInstalled => InstallationState == InstallState.Installed;

    /// <summary>Whether the lib manager should try to initialize this module.</summary>
    public bool Instantiatable
    {
        get => _instantiatable;
        set => SetField(ref _instantiatable, value);
    }

    /// <summary>Whether this module is allowed to claim and send eye tracking data.</summary>
    public bool EnableEye
    {
        get => _enableEye;
        set => SetField(ref _enableEye, value);
    }

    /// <summary>Whether this module is allowed to claim and send facial expression tracking data.</summary>
    public bool EnableExpression
    {
        get => _enableExpression;
        set => SetField(ref _enableExpression, value);
    }

    /// <summary>Whether this module is allowed to send head pose tracking data.</summary>
    public bool EnableHead
    {
        get => _enableHead;
        set => SetField(ref _enableHead, value);
    }

    /// <summary>Position in the load order; lower values are initialized first.</summary>
    public int Order
    {
        get => _order;
        set => SetField(ref _order, value);
    }

    // Order, Instantiatable, and per-channel flags live in ModuleLoadOrder.json. Never write them back to module.json,
    // which is owned by upstream's ModuleInstaller and rewritten on module updates.
#pragma warning disable CA1822 // Newtonsoft only discovers instance ShouldSerialize* methods
    public bool ShouldSerializeOrder() => false;
    public bool ShouldSerializeInstantiatable() => false;
    public bool ShouldSerializeEnableEye() => false;
    public bool ShouldSerializeEnableExpression() => false;
    public bool ShouldSerializeEnableHead() => false;

    // Older builds wrote "Local"; upstream renamed it to IsLocal.
    [JsonProperty("Local")]
    private bool LegacyLocal
    {
        get => IsLocal;
        set => IsLocal |= value;
    }

    public bool ShouldSerializeLegacyLocal() => false;
#pragma warning restore CA1822

    /// <summary>Key used to persist load-order preferences. Legacy modules all share Guid.Empty, so fall back to the DLL name.</summary>
    [JsonIgnore]
    public string LoadOrderKey => ModuleId != System.Guid.Empty ? ModuleId.ToString() : $"local:{DllFileName}";

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    private void OnPropertyChanged(string? propertyName) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
