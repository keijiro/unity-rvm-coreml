using Rvm.CoreML;
using UnityEngine;

namespace Rvm.Demo {

public sealed class DemoController : MonoBehaviour
{
    [SerializeField] DemoInput _source = null;
    [SerializeField] PresentationPipeline _presentation = null;
    [SerializeField] OutputDisplay _display = null;
    [SerializeField] DemoView _view = null;

    // MonoBehaviour implementation

    void OnEnable()
    {
        _display.Initialize();
        _presentation.Initialize(_display);
        _source.SynchronizationResetRequested += OnSynchronizationResetRequested;
        _source.Initialize();

        _view.SourceSelectionChanged += OnSourceSelectionChanged;
        _view.ComputeUnitsChanged += OnComputeUnitsChanged;
        _view.LockStepSyncChanged += OnLockStepSyncChanged;
        _view.SetSources(_source.SourceNames, _source.SelectedSourceIndex);
        _view.SetComputeUnits(_presentation.ComputeUnits);
        _view.SetLockStepSync(_presentation.LockStepSync);
        _view.SetImages(
            _display.InputTexture,
            _display.AlphaTexture,
            _display.CompositeTexture,
            false
        );
        _view.Initialize();

        _source.SelectSource(_source.SelectedSourceIndex);
    }

    void Update()
    {
        if (_source.TryGetFrame(out var frame))
            _presentation.Enqueue(frame);

        _presentation.Tick();
        var displayUpdated = _display.Tick();
        _view.SetImages(
            _display.InputTexture,
            _display.AlphaTexture,
            _display.CompositeTexture,
            displayUpdated
        );
        _view.SetStatus(
            _source.StatusMessage,
            _presentation.LastError,
            _presentation.InferenceTime
        );
    }

    void OnDisable()
    {
        if (_view != null)
        {
            _view.SourceSelectionChanged -= OnSourceSelectionChanged;
            _view.ComputeUnitsChanged -= OnComputeUnitsChanged;
            _view.LockStepSyncChanged -= OnLockStepSyncChanged;
            _view.Release();
        }

        if (_source != null)
        {
            _source.SynchronizationResetRequested -= OnSynchronizationResetRequested;
            _source.Release();
        }

        _presentation?.Release();
        _display?.Release();
    }

    // Event handlers

    void OnSourceSelectionChanged(int index)
    {
        _source.SelectSource(index);
        _view.SetSelectedSource(_source.SelectedSourceIndex);
    }

    void OnComputeUnitsChanged(ComputeUnits units)
    {
        _presentation.SetComputeUnits(units);
        _view.SetComputeUnits(_presentation.ComputeUnits);
    }

    void OnLockStepSyncChanged(bool enabled)
    {
        _presentation.SetLockStepSync(enabled);
        _view.SetLockStepSync(_presentation.LockStepSync);
    }

    void OnSynchronizationResetRequested() =>
        _presentation.ResetSynchronization();
}

} // namespace Rvm.Demo
