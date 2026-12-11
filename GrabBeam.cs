using Astra.Sdk;
using UnityEngine;

namespace AstraRepo
{
    /// <summary>
    /// Her grab beam: while she carries something, the game's own yellow beam runs from her hand to it, as
    /// every player's does (asked for in a live check, 2026-12-11). Its look is the local player's beam, copied
    /// once (<c>PhysGrabber.physGrabBeam</c>'s line: material, width, colours, layer); its shape is the
    /// game's (<c>PhysGrabBeam.DrawCurve</c>): a curve from the hand through the point the thing is pulled
    /// to, onto the thing, its texture scrolling at the game's speed. Only drawn: it touches nothing.
    /// </summary>
    static class GrabBeam
    {
        static readonly GameType PhysGrabberT = GameType.Find("PhysGrabber");
        static readonly GameType PhysGrabBeamT = GameType.Find("PhysGrabBeam");
        static readonly Member<GameObject> PlayerBeam = PhysGrabberT.Member<GameObject>("physGrabBeam");
        static readonly Member<Vector2> ScrollSpeed = PhysGrabBeamT.Member<Vector2>("scrollSpeed");
        static readonly Member<float> CurveStrength = PhysGrabBeamT.Member<float>("CurveStrength");

        const int Points = 20;
        static readonly Vector3[] curve = new Vector3[Points];

        static LineRenderer line;
        static Material material;
        static Vector2 scroll = new Vector2(5f, 0f);
        static float strength = 1f;
        static Vector3 bendSmooth;
        static bool shown;

        /// <summary>Every frame, after her place for it is known: the beam drawn while she holds something,
        /// hidden otherwise.</summary>
        public static void Draw(Work work)
        {
            if (work == null || !work.Beam(out var hand, out var bend, out var at) || !Make())
            {
                Hide();
                return;
            }
            if (!shown)
            {
                bendSmooth = bend;
                shown = true;
            }
            bendSmooth = Vector3.Lerp(bendSmooth, bend, Time.deltaTime * 10f);
            var p1 = bendSmooth * strength;
            for (int i = 0; i < Points; i++)
            {
                float t = i / (Points - 1f);
                float u = 1f - t;
                curve[i] = u * u * hand + 2f * u * t * p1 + t * t * at;
            }
            line.positionCount = Points;
            line.SetPositions(curve);
            if (material != null) material.mainTextureOffset = Time.time * scroll;
            line.enabled = true;
        }

        public static void Hide()
        {
            shown = false;
            if (line != null) line.enabled = false;
        }

        /// <summary>Her line, made once from the local player's: false while the game has none to copy.</summary>
        static bool Make()
        {
            if (line != null) return true;
            var grabber = PhysGrabberT.Static<object>("instance");
            var source = grabber != null ? PlayerBeam.Get(grabber) : null;
            var from = source != null ? source.GetComponent<LineRenderer>() : null;
            if (from == null) return false;
            var go = new GameObject("Astra grab beam");
            Object.DontDestroyOnLoad(go);
            go.layer = source.layer;
            line = go.AddComponent<LineRenderer>();
            material = from.sharedMaterial != null ? new Material(from.sharedMaterial) : null;
            line.sharedMaterial = material;
            line.useWorldSpace = true;
            line.widthCurve = from.widthCurve;
            line.widthMultiplier = from.widthMultiplier;
            line.colorGradient = from.colorGradient;
            line.textureMode = from.textureMode;
            line.alignment = from.alignment;
            line.numCapVertices = from.numCapVertices;
            line.numCornerVertices = from.numCornerVertices;
            line.shadowCastingMode = from.shadowCastingMode;
            line.receiveShadows = from.receiveShadows;
            line.sortingLayerID = from.sortingLayerID;
            line.sortingOrder = from.sortingOrder;
            line.enabled = false;
            var script = (PhysGrabBeamT.ClrType != null ? source.GetComponent(PhysGrabBeamT.ClrType) : null);
            if (script != null)
            {
                scroll = ScrollSpeed.Get(script, scroll);
                strength = CurveStrength.Get(script, 1f);
            }
            return true;
        }
    }
}
