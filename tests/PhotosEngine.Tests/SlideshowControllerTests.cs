using App.ViewModels;

namespace PhotosEngine.Tests;

public class SlideshowControllerTests
{
    [Fact]
    public void Tick_DoesNothing_WhenNotRunning()
    {
        var controller = new SlideshowController { IntervalSeconds = 5 };
        var advanceCount = 0;
        controller.Advanced += () => advanceCount++;

        controller.Tick(10);

        Assert.Equal(0, advanceCount);
    }

    [Fact]
    public void Tick_FiresAdvanced_OnceIntervalElapsed()
    {
        var controller = new SlideshowController { IntervalSeconds = 5 };
        var advanceCount = 0;
        controller.Advanced += () => advanceCount++;
        controller.Start();

        controller.Tick(2);
        Assert.Equal(0, advanceCount);

        controller.Tick(3);
        Assert.Equal(1, advanceCount);
    }

    [Fact]
    public void Tick_FiresAdvancedRepeatedly_AsTimeKeepsElapsing()
    {
        var controller = new SlideshowController { IntervalSeconds = 2 };
        var advanceCount = 0;
        controller.Advanced += () => advanceCount++;
        controller.Start();

        for (var i = 0; i < 10; i++)
        {
            controller.Tick(1);
        }

        Assert.Equal(5, advanceCount);
    }

    [Fact]
    public void Stop_ResetsElapsedTime_AndStopsFiringAdvanced()
    {
        var controller = new SlideshowController { IntervalSeconds = 5 };
        var advanceCount = 0;
        controller.Advanced += () => advanceCount++;
        controller.Start();

        controller.Tick(4);
        controller.Stop();
        controller.Tick(4);

        Assert.Equal(0, advanceCount);
        Assert.False(controller.IsRunning);
    }

    [Fact]
    public void Toggle_SwitchesRunningState()
    {
        var controller = new SlideshowController();

        Assert.False(controller.IsRunning);
        controller.Toggle();
        Assert.True(controller.IsRunning);
        controller.Toggle();
        Assert.False(controller.IsRunning);
    }

    [Fact]
    public void ChangingIntervalSeconds_TakesEffectOnNextTick()
    {
        var controller = new SlideshowController { IntervalSeconds = 10 };
        var advanceCount = 0;
        controller.Advanced += () => advanceCount++;
        controller.Start();

        controller.Tick(3);
        controller.IntervalSeconds = 2; // user drags the duration slider mid-slideshow
        controller.Tick(1);

        Assert.Equal(1, advanceCount);
    }
}
