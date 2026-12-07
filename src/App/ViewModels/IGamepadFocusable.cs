namespace App.ViewModels;

/// <summary>
/// One cell of whichever grid currently holds the gamepad's focus ring: a thumbnail (All Photos and
/// Months modes) or a year tile (Years mode). Lets MainViewModel's "Gamepad focus navigation" region
/// move the ring with the same index arithmetic (<c>Math.Clamp</c> against a flat list, stepping by
/// <see cref="MainViewModel.GridColumnsEstimate"/> for Up/Down) regardless of which of the 3 view
/// modes is active, instead of three separate copies of that logic — see
/// <see cref="MainViewModel"/>'s private <c>CurrentFocusItems</c>.
/// </summary>
public interface IGamepadFocusable
{
    bool IsFocused { get; set; }
}
