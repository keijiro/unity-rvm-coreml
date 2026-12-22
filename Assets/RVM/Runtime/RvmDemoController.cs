using System.Collections;
using UnityEngine;
using UnityEngine.Scripting.APIUpdating;

namespace Rvm.CoreML.Demo
{

[MovedFrom(true, "Rvm", "Rvm.Demo")]
public sealed class RvmDemoController : MonoBehaviour
{
    [SerializeField] RvmInputSource _source = null;
    [SerializeField] RvmPresentationPipeline _presentation = null;
    [SerializeField] RvmOutputDisplay _display = null;
    [SerializeField] RvmDemoView _view = null;

    // MonoBehaviour implementation

    void OnEnable()
    {
        _display.Initialize();
        _presentation.Initialize(_display);
        _source.SynchronizationResetRequested += OnSynchronizationResetRequested;

        _view.SourceSelectionChanged += OnSourceSelectionChanged;
        _view.MatteTriggeredSyncChanged += OnMatteTriggeredSyncChanged;
        _view.SetMatteTriggeredSync(_presentation.MatteTriggeredSync);
        _view.SetImages(
            _display.InputTexture,
            _display.AlphaTexture,
            _display.CompositeTexture,
            false
        );
        _view.Initialize();

        StartCoroutine(InitializeSource());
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
            _view.MatteTriggeredSyncChanged -= OnMatteTriggeredSyncChanged;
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

    // Source initialization

    IEnumerator InitializeSource()
    {
        // iOS lists no cameras until the user grants access, so the prompt must come
        // before the source catalog is built. Other platforms defer it until a camera
        // is actually selected.
        if (Application.platform == RuntimePlatform.IPhonePlayer &&
            !Application.HasUserAuthorization(UserAuthorization.WebCam))
            yield return Application.RequestUserAuthorization(UserAuthorization.WebCam);

        _source.Initialize();
        _view.SetSources(_source.SourceNames, _source.SelectedSourceIndex);
        _source.SelectSource(_source.SelectedSourceIndex);
    }

    // Event handlers

    void OnSourceSelectionChanged(int index)
    {
        _source.SelectSource(index);
        _view.SetSelectedSource(_source.SelectedSourceIndex);
    }

    void OnMatteTriggeredSyncChanged(bool enabled)
    {
        _presentation.SetMatteTriggeredSync(enabled);
        _view.SetMatteTriggeredSync(_presentation.MatteTriggeredSync);
    }

    void OnSynchronizationResetRequested() =>
        _presentation.ResetSynchronization();
}

} // namespace Rvm.CoreML.Demo
