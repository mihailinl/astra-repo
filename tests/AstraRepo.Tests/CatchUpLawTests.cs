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

        [Fact]
        public void Round_a_wall_a_standing_player_is_as_far_as_the_way_to_them()
        {
            // 5 m off through the wall, 12 by the corridors: her pace is the way's, not the line's, so the follower,
            // which counts the way, takes her over at the same pace.
            float byTheWay = CatchUpLaw.Pace(0, 5f, Stop, 1f, 12f - Stop);
            Assert.Equal(CatchUpLaw.Pace(0, 12f, Stop), byTheWay, 3);
            Assert.True(byTheWay > CatchUpLaw.Pace(0, 5f, Stop) + 1f);
            // Straight to you the way is no longer than the line, and a way shorter than it (its end put on the mesh
            // short of you) does not slow her.
            Assert.Equal(CatchUpLaw.Pace(0, 5f, Stop), CatchUpLaw.Pace(0, 5f, Stop, 1f, 5f - Stop), 3);
            Assert.Equal(CatchUpLaw.Pace(0, 5f, Stop), CatchUpLaw.Pace(0, 5f, Stop, 1f, 1f), 3);
            Assert.Equal(CatchUpLaw.Pace(0, 5f, Stop), CatchUpLaw.Pace(0, 5f, Stop, 1f, float.NaN), 3);
            // You walking, only the line counts, as it does for the follower.
            Assert.Equal(CatchUpLaw.Pace(2f, 5f, Stop), CatchUpLaw.Pace(2f, 5f, Stop, 1f, 12f), 3);
        }

        [Fact]
        public void Her_own_metre_is_her_size_below_one_and_its_root_above()
        {
            Assert.Equal(1f, CatchUpLaw.Metre(1.55f, 1.55f), 3);
            Assert.Equal(0.5f, CatchUpLaw.Metre(0.775f, 1.55f), 3); // half her size: half her pace, no hurry in it
            Assert.Equal((float)System.Math.Sqrt(2), CatchUpLaw.Metre(3.1f, 1.55f), 3);
            Assert.Equal(1.2f, CatchUpLaw.Metre(1.86f, 1.86f), 3); // a taller body of this game's own
            Assert.Equal(1f, CatchUpLaw.Metre(0, 1.55f));
            Assert.Equal(1f, CatchUpLaw.Metre(1.55f, float.NaN));
        }
    }
}
