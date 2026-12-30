using UnityStarter.UI;
using UnityEngine;

namespace GameJam.Scene
{
    /// <summary>
    /// Pure value configuration for the GridWipe transition visual. Kept independent of any scene navigation API.
    /// </summary>
    public readonly struct GridWipeTransitionData
    {
        public float EnterDuration { get; }
        public float ExitDuration { get; }
        public float LoadingDelay { get; }
        public GridWipePattern EnterPattern { get; }
        public GridWipePattern ExitPattern { get; }
        public GridWipeTileAnim EnterAnim { get; }
        public GridWipeTileAnim ExitAnim { get; }
        public GridWipeTileShape Shape { get; }
        public Texture EnterTextureA { get; }
        public Texture EnterTextureB { get; }

        public GridWipeTransitionData(
            float enterDuration = 0.5f,
            float exitDuration = 0.5f,
            float loadingDelay = 0f,
            GridWipePattern enterPattern = GridWipePattern.DiagonalBottomLeft,
            GridWipePattern exitPattern = GridWipePattern.Random,
            GridWipeTileAnim enterAnim = GridWipeTileAnim.Shrink,
            GridWipeTileAnim exitAnim = GridWipeTileAnim.ShrinkAndFade,
            GridWipeTileShape shape = GridWipeTileShape.Square,
            Texture enterTextureA = null,
            Texture enterTextureB = null)
        {
            EnterDuration = Mathf.Max(0.01f, enterDuration);
            ExitDuration = Mathf.Max(0.01f, exitDuration);
            LoadingDelay = Mathf.Max(0f, loadingDelay);
            EnterPattern = enterPattern;
            ExitPattern = exitPattern;
            EnterAnim = enterAnim;
            ExitAnim = exitAnim;
            Shape = shape;
            EnterTextureA = enterTextureA;
            EnterTextureB = enterTextureB;
        }
    }
}
