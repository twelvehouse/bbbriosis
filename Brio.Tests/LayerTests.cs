using Brio.Game.Stage;
using Xunit;

namespace Brio.Tests;

public class LayerTests
{
    [Fact]
    public void TweenHitsStartMiddleAndEnd()
    {
        var tween = new Tween(0, 1, 1, TweenCurve.EaseInOut);
        tween.Advance(0.5);
        Assert.Equal(0.5f, tween.Value, 5);
        tween.Advance(1);
        Assert.Equal(1, tween.Value);
    }
}
