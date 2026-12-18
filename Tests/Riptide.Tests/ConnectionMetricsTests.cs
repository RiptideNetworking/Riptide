using Riptide.Utils;
using Xunit;

namespace Riptide.Tests
{
    /// <summary>Tests for <see cref="ConnectionMetrics"/>, which the automatic quality disconnect reads from.</summary>
    public class ConnectionMetricsTests
    {
        /// <summary>How many notify results the rolling loss window holds.</summary>
        private const int RollingWindow = 64;

        [Fact]
        public void FreshMetricsReportNoLoss()
        {
            ConnectionMetrics metrics = new ConnectionMetrics();

            Assert.Equal(0, metrics.RollingNotifyLost);
            Assert.Equal(0, metrics.RollingNotifyDelivered);
            Assert.Equal(0f, metrics.RollingNotifyLossRate);
        }

        /// <summary>The loss rate divides by a fixed 64 rather than by however many results have been collected so
        /// far. Dividing by the sample count would make the very first loss read as a 100% loss rate and close an
        /// otherwise healthy connection, so the rate deliberately under-reports until the window has filled.</summary>
        [Fact]
        public void TheLossRateDividesByTheFullWindowEvenBeforeItHasFilled()
        {
            ConnectionMetrics metrics = new ConnectionMetrics();

            metrics.LostNotify();

            Assert.Equal(1, metrics.RollingNotifyLost);
            Assert.Equal(1f / RollingWindow, metrics.RollingNotifyLossRate);
        }

        [Fact]
        public void AFullyLostWindowReportsATotalLossRate()
        {
            ConnectionMetrics metrics = new ConnectionMetrics();

            for (int i = 0; i < RollingWindow; i++)
                metrics.LostNotify();

            Assert.Equal(RollingWindow, metrics.RollingNotifyLost);
            Assert.Equal(1f, metrics.RollingNotifyLossRate);
        }

        [Fact]
        public void TheRollingWindowForgetsResultsOlderThanItsSize()
        {
            ConnectionMetrics metrics = new ConnectionMetrics();

            for (int i = 0; i < RollingWindow; i++)
                metrics.LostNotify();
            for (int i = 0; i < RollingWindow; i++)
                metrics.DeliveredNotify();

            Assert.Equal(0, metrics.RollingNotifyLost);
            Assert.Equal(RollingWindow, metrics.RollingNotifyDelivered);
            Assert.Equal(0f, metrics.RollingNotifyLossRate);
        }

        [Fact]
        public void AFilledWindowTracksTheMostRecentResults()
        {
            ConnectionMetrics metrics = new ConnectionMetrics();

            for (int i = 0; i < RollingWindow; i++)
                metrics.DeliveredNotify();
            metrics.LostNotify();

            Assert.Equal(1, metrics.RollingNotifyLost);
            Assert.Equal(RollingWindow - 1, metrics.RollingNotifyDelivered);
        }

        /// <summary>Rolling values describe recent connection quality, so resetting the per-interval counters must
        /// leave them alone or a periodic reset would hide a failing link.</summary>
        [Fact]
        public void ResetClearsTheRunningTotalsButNotTheRollingWindow()
        {
            ConnectionMetrics metrics = new ConnectionMetrics();
            metrics.LostNotify();
            metrics.DeliveredNotify();
            metrics.ReceivedNotify(100);
            metrics.SentNotify(50);

            metrics.Reset();

            Assert.Equal(0, metrics.NotifyLost);
            Assert.Equal(0, metrics.NotifyDelivered);
            Assert.Equal(0, metrics.NotifyBytesIn);
            Assert.Equal(0, metrics.NotifyBytesOut);

            Assert.Equal(1, metrics.RollingNotifyLost);
            Assert.Equal(1, metrics.RollingNotifyDelivered);
        }

        [Fact]
        public void TotalsAddUpAcrossEverySendMode()
        {
            ConnectionMetrics metrics = new ConnectionMetrics();
            metrics.ReceivedUnreliable(10);
            metrics.ReceivedNotify(20);
            metrics.ReceivedReliable(30);
            metrics.SentUnreliable(1);
            metrics.SentNotify(2);
            metrics.SentReliable(3);

            Assert.Equal(60, metrics.BytesIn);
            Assert.Equal(6, metrics.BytesOut);
            Assert.Equal(3, metrics.MessagesIn);
            Assert.Equal(3, metrics.MessagesOut);
        }
    }

    /// <summary>Tests for <see cref="RollingStat"/>, which tracks how many attempts recent reliable sends took.</summary>
    public class RollingStatTests
    {
        [Fact]
        public void TheMeanCoversOnlyTheValuesAddedSoFar()
        {
            RollingStat stat = new RollingStat(4);
            stat.Add(1);
            stat.Add(2);
            stat.Add(3);
            stat.Add(4);

            Assert.Equal(2.5, stat.Mean, 10);
        }

        [Fact]
        public void AddingPastTheSampleSizeReplacesTheOldestValue()
        {
            RollingStat stat = new RollingStat(4);
            stat.Add(1);
            stat.Add(2);
            stat.Add(3);
            stat.Add(4);

            stat.Add(5); // Pushes the 1 out

            Assert.Equal(3.5, stat.Mean, 10);
        }

        [Fact]
        public void VarianceAndStandardDeviationDescribeTheSpread()
        {
            RollingStat stat = new RollingStat(4);
            stat.Add(1);
            stat.Add(2);
            stat.Add(3);
            stat.Add(4);

            Assert.Equal(5.0 / 3.0, stat.Variance, 10);
            Assert.Equal(System.Math.Sqrt(5.0 / 3.0), stat.StandardDev, 10);
        }

        [Fact]
        public void ASingleValueHasNoSpread()
        {
            RollingStat stat = new RollingStat(4);
            stat.Add(7);

            Assert.Equal(7, stat.Mean, 10);
            Assert.Equal(0, stat.Variance);
            Assert.Equal(0, stat.StandardDev);
        }

        /// <summary>A round trip time which has not been measured yet arrives as a non-number, and letting one in
        /// would poison the mean permanently.</summary>
        [Fact]
        public void NonFiniteValuesAreIgnored()
        {
            RollingStat stat = new RollingStat(4);
            stat.Add(2);

            stat.Add(double.NaN);
            stat.Add(double.PositiveInfinity);
            stat.Add(double.NegativeInfinity);

            Assert.Equal(2, stat.Mean, 10);
        }
    }
}
