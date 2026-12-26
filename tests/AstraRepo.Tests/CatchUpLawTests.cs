using Xunit;

namespace AstraRepo.Tests
{
    public class CatchUpLawTests
    {
        const float Stop = 1.8f;

        [Fact]
        public void Walking_back_from_far_she_goes_by_the_followers_law_not_at_one_pace()
        {
            // You run (5 m/s, a sprint): your pace and a catch-up; her gait then runs her at her run at most. It was
            // 3 however you went: running from her, you saw her fall behind at a walk.
            Assert.True(CatchUpLaw.Pace(5f, 10f, Stop) >= 5f);
            Assert.True(CatchUpLaw.Pace(3f, 10f, Stop) > 3f);
            // You walk: never slower than a brisk walk back.
            Assert.Equal(CatchUpLaw.Least, CatchUpLaw.Pace(1.2f, 8f, Stop));
            // You stand: the foundation's walk up. A jog from afar, a walk over the last metres, slower as she nears,
            // so that the follower she is handed to goes on at the pace she comes in at.
            float standing = CatchUpLaw.Pace(0, 10f, Stop);
            Assert.Equal(2.295f, standing, 3);
            Assert.Equal(3.8f, CatchUpLaw.Pace(0, 20f, Stop), 3);
            Assert.Equal(1.7f, CatchUpLaw.Pace(0, 8f, Stop), 3);
            Assert.Equal(0.8125f, CatchUpLaw.Pace(0, 3.5f, Stop), 3);
            Assert.Equal(0.55f, CatchUpLaw.Pace(0, 0f, Stop), 3);
            // Of her own metres: at half her size, half as fast over the same share of the way.
            Assert.Equal(0.5f * 1.7f, CatchUpLaw.Pace(0, Stop + CatchUpLaw.FollowerStopsShort + 3f, Stop, 0.5f), 3);
            Assert.Equal(standing, CatchUpLaw.Pace(0, 10f, Stop, float.NaN));
            // The farther behind a walker, the quicker, by the follower's catch-up.
            Assert.True(CatchUpLaw.Pace(2.5f, 20f, Stop) >= CatchUpLaw.Pace(2.5f, 9f, Stop));
            // Nothing that is no number makes her pace one.
            Assert.Equal(standing, CatchUpLaw.Pace(float.NaN, 10f, Stop)); // no pace: as if you stand
            Assert.Equal(CatchUpLaw.Least, CatchUpLaw.Pace(5f, float.NaN, Stop));
            Assert.Equal(standing, CatchUpLaw.Pace(float.PositiveInfinity, 10f, Stop));
        }
    }
}
