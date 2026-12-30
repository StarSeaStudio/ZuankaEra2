using System;
using FlaxEngine;
using FlaxEngine.GUI;

/// <summary>
/// Attach this script to a UIControl actor whose control is a Button.
/// When the button is clicked, the current scene is replaced by TargetScene
/// (for example: Home page -> Game).
/// </summary>
public class SceneTransporter : Script
{
    /// <summary>
    /// The scene to load when the button is clicked. Drag a scene asset here in the editor.
    /// </summary>
    [Tooltip("Scene to load when the button is clicked (e.g. your game scene).")]
    public SceneReference TargetScene;

    private Button _button;

    /// <inheritdoc />
    public override void OnEnable()
    {
        var uiControl = Actor as UIControl;
        _button = uiControl?.Control as Button;

        if (_button == null)
        {
            Debug.LogError("SceneTransporter must be attached to a UIControl actor that uses a Button control.", this);
            return;
        }

        _button.Clicked += GoToScene;
    }

    /// <inheritdoc />
    public override void OnDisable()
    {
        if (_button != null)
        {
            _button.Clicked -= GoToScene;
            _button = null;
        }
    }

    /// <summary>
    /// Replaces the currently loaded scene(s) with TargetScene.
    /// Can also be called from other scripts or UI events.
    /// </summary>
    public void GoToScene()
    {
        if (TargetScene.ID == Guid.Empty)
        {
            Debug.LogWarning("SceneTransporter: no TargetScene assigned.", this);
            return;
        }

        // Async load: the old scene stays visible until the new one is ready.
        Level.ChangeSceneAsync(TargetScene.ID);
    }
}