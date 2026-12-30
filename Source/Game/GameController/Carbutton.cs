using FlaxEngine;
using FlaxEngine.GUI;
using Game;
/// <summary>
/// Attach this script to a UIControl actor whose control is a Button.
/// Each click switches to the next car (Maple-Q -> Default-car -> ... -> back to the first).
/// </summary>
public class CarButton : Script
{
    /// <summary>
    /// The CarManager script in the scene. Leave empty to find it automatically.
    /// </summary>
    [Tooltip("The CarManager script. If empty, the first CarManager in the scene is used.")]
    public CarManager Manager;

    /// <summary>
    /// If enabled, the button goes to the previous car instead of the next one.
    /// </summary>
    [Tooltip("Tick this for a 'previous car' button.")]
    public bool Previous;

    private Button _button;

    /// <inheritdoc />
    public override void OnEnable()
    {
        var uiControl = Actor as UIControl;
        _button = uiControl?.Control as Button;

        if (_button == null)
        {
            Debug.LogError("CarButton must be attached to a UIControl actor that uses a Button control.", this);
            return;
        }

        _button.Clicked += OnClicked;
    }

    /// <inheritdoc />
    public override void OnDisable()
    {
        if (_button != null)
        {
            _button.Clicked -= OnClicked;
            _button = null;
        }
    }

    private void OnClicked()
    {
        // Find the manager the first time if it wasn't assigned in the editor
        if (Manager == null)
            Manager = Level.FindScript<CarManager>();

        if (Manager == null)
        {
            Debug.LogWarning("CarButton: no CarManager found in the scene.", this);
            return;
        }

        if (Previous)
            Manager.PreviousCar();
        else
            Manager.NextCar();
    }
}