using System;
using System.Collections.Generic;
using Rvm.CoreML;
using UnityEngine;
using UnityEngine.UIElements;

namespace Rvm.Demo {

[RequireComponent(typeof(PanelRenderer))]
public sealed class DemoView : MonoBehaviour
{
    const float MobileReferenceDpi = 160;

    readonly List<string> _sourceChoices = new();
    PanelRenderer _panelRenderer;
    Image _cameraImage;
    Image _alphaImage;
    Image _compositeImage;
    Label _statusLabel;
    DropdownField _sourceDropdown;
    EnumField _computeDropdown;
    Toggle _lockStepSyncToggle;
    Texture _inputTexture;
    Texture _alphaTexture;
    Texture _compositeTexture;
    int _uiVersion = -1;
    int _selectedSourceIndex = -1;
    ComputeUnits _computeUnits;
    bool _lockStepSync;
    string _statusMessage;
    string _errorMessage;
    double _inferenceTime;

    internal event Action<int> SourceSelectionChanged;
    internal event Action<ComputeUnits> ComputeUnitsChanged;
    internal event Action<bool> LockStepSyncChanged;

    internal void Initialize()
    {
        _uiVersion = -1;
        _panelRenderer = GetComponent<PanelRenderer>();

        // The panel's 96 DPI reference suits a desktop display, but an iPhone
        // 15 Pro Max reports 460 DPI, which scales the layout 4.8x and leaves
        // it a 580 x 270 canvas. Treating a UI pixel as an iOS point (about
        // 1/160 inch) gives the layout room. The check is false in the Editor,
        // so the shared asset is never modified there.
        if (Application.platform == RuntimePlatform.IPhonePlayer)
            _panelRenderer.panelSettings.referenceDpi = MobileReferenceDpi;

        _panelRenderer.RegisterUIReloadCallback(OnUIReload);
    }

    internal void Release()
    {
        if (_panelRenderer != null)
            _panelRenderer.UnregisterUIReloadCallback(OnUIReload);
        _panelRenderer = null;
        UnbindUI();
    }

    internal void SetSources(IReadOnlyList<string> choices, int selectedIndex)
    {
        _sourceChoices.Clear();
        if (choices != null)
        {
            for (var index = 0; index < choices.Count; index++)
                _sourceChoices.Add(choices[index]);
        }
        _selectedSourceIndex = selectedIndex;
        BindSourceDropdown();
    }

    internal void SetSelectedSource(int index)
    {
        _selectedSourceIndex = index;
        if (_sourceDropdown == null) return;
        if (index >= 0 && index < _sourceChoices.Count)
            _sourceDropdown.SetValueWithoutNotify(_sourceChoices[index]);
        else
            _sourceDropdown.SetValueWithoutNotify(string.Empty);
    }

    internal void SetComputeUnits(ComputeUnits units)
    {
        _computeUnits = units;
        _computeDropdown?.SetValueWithoutNotify(units);
    }

    internal void SetLockStepSync(bool enabled)
    {
        _lockStepSync = enabled;
        _lockStepSyncToggle?.SetValueWithoutNotify(enabled);
    }

    internal void SetImages(
        Texture input,
        Texture alpha,
        Texture composite,
        bool repaint
    )
    {
        _inputTexture = input;
        _alphaTexture = alpha;
        _compositeTexture = composite;
        ApplyImage(_cameraImage, input, repaint);
        ApplyImage(_alphaImage, alpha, repaint);
        ApplyImage(_compositeImage, composite, repaint);
    }

    internal void SetStatus(string status, string error, double inferenceTime)
    {
        _statusMessage = status;
        _errorMessage = error;
        _inferenceTime = inferenceTime;
        RefreshStatus();
    }

    void OnUIReload(PanelRenderer renderer, VisualElement root, int version)
    {
        if (root == null || version == _uiVersion) return;
        _uiVersion = version;

        UnbindUI();
        _cameraImage = root.Q<Image>("cameraImage");
        _alphaImage = root.Q<Image>("alphaImage");
        _compositeImage = root.Q<Image>("compositeImage");
        _statusLabel = root.Q<Label>("statusLabel");
        _sourceDropdown = root.Q<DropdownField>("sourceDropdown");
        _computeDropdown = root.Q<EnumField>("computeDropdown");
        _lockStepSyncToggle = root.Q<Toggle>("lockStepSyncToggle");

        _cameraImage.scaleMode = ScaleMode.ScaleToFit;
        _alphaImage.scaleMode = ScaleMode.ScaleToFit;
        _compositeImage.scaleMode = ScaleMode.ScaleToFit;
        _cameraImage.uv = new Rect(0, 0, 1, 1);
        BindSourceDropdown();
        BindComputeDropdown();
        BindLockStepSyncToggle();
        SetImages(_inputTexture, _alphaTexture, _compositeTexture, true);
        RefreshStatus();
    }

    void UnbindUI()
    {
        if (_sourceDropdown != null)
            _sourceDropdown.UnregisterValueChangedCallback(OnSourceDropdownChanged);
        if (_computeDropdown != null)
            _computeDropdown.UnregisterValueChangedCallback(OnComputeDropdownChanged);
        if (_lockStepSyncToggle != null)
            _lockStepSyncToggle.UnregisterValueChangedCallback(
                OnLockStepSyncChanged
            );
        _sourceDropdown = null;
        _computeDropdown = null;
        _lockStepSyncToggle = null;
        _cameraImage = null;
        _alphaImage = null;
        _compositeImage = null;
        _statusLabel = null;
    }

    void BindSourceDropdown()
    {
        if (_sourceDropdown == null) return;

        _sourceDropdown.UnregisterValueChangedCallback(OnSourceDropdownChanged);
        _sourceDropdown.choices = new List<string>(_sourceChoices);
        _sourceDropdown.SetEnabled(_sourceChoices.Count > 0);
        SetSelectedSource(_selectedSourceIndex);
        _sourceDropdown.RegisterValueChangedCallback(OnSourceDropdownChanged);
    }

    void BindComputeDropdown()
    {
        if (_computeDropdown == null) return;

        _computeDropdown.UnregisterValueChangedCallback(OnComputeDropdownChanged);
        _computeDropdown.Init(_computeUnits);
        _computeDropdown.RegisterValueChangedCallback(OnComputeDropdownChanged);
    }

    void BindLockStepSyncToggle()
    {
        if (_lockStepSyncToggle == null) return;

        _lockStepSyncToggle.UnregisterValueChangedCallback(
            OnLockStepSyncChanged
        );
        _lockStepSyncToggle.SetValueWithoutNotify(_lockStepSync);
        _lockStepSyncToggle.RegisterValueChangedCallback(
            OnLockStepSyncChanged
        );
    }

    void OnSourceDropdownChanged(ChangeEvent<string> change)
    {
        _selectedSourceIndex = _sourceDropdown.index;
        SourceSelectionChanged?.Invoke(_selectedSourceIndex);
    }

    void OnComputeDropdownChanged(ChangeEvent<Enum> change)
    {
        _computeUnits = (ComputeUnits)change.newValue;
        ComputeUnitsChanged?.Invoke(_computeUnits);
    }

    void OnLockStepSyncChanged(ChangeEvent<bool> change)
    {
        _lockStepSync = change.newValue;
        LockStepSyncChanged?.Invoke(change.newValue);
    }

    void RefreshStatus()
    {
        if (_statusLabel == null) return;
        _statusLabel.tooltip = string.IsNullOrEmpty(_errorMessage) ?
            _statusMessage : _errorMessage;
        _statusLabel.text = string.IsNullOrEmpty(_errorMessage) && _inferenceTime > 0 ?
            $"{_inferenceTime:F1} ms" : "—";
    }

    static void ApplyImage(Image image, Texture texture, bool repaint)
    {
        if (image == null) return;
        var changed = image.image != texture;
        if (changed) image.image = texture;
        if (changed || repaint) image.MarkDirtyRepaint();
    }
}

} // namespace Rvm.Demo
