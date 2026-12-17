using System.Numerics;
using Isopixel.Core.Iso;
using Isopixel.Core.Models;
using Isopixel.Render;
using Isopixel.Sim;

namespace Isopixel.Tests.Models;

public sealed class ModelTests
{
    private static ModelData Person() => GlbReader.Parse(File.ReadAllBytes(Path.Combine(RepoRoot.SampleAssets, "models", "person.glb")));

    [Fact]
    public void ShippedModelParsesWithSkeletonAndClips()
    {
        var model = Person();
        Assert.Equal(7, model.JointCount);
        Assert.Equal(452, model.Vertices.Length);
        Assert.Equal(0, model.Indices.Length % 3);
        Assert.All(model.Indices, i => Assert.True(i < model.Vertices.Length));
        Assert.Equal(["hips", "torso", "head", "arm_l", "arm_r", "leg_l", "leg_r"], model.JointNames);
        Assert.Equal([-1, 0, 1, 1, 1, 0, 0], model.JointParents);
        Assert.Equal(2f, model.Clips[model.ClipIndex("idle")].Duration, 1e-4f);
        Assert.Equal(1f, model.Clips[model.ClipIndex("walk")].Duration, 1e-4f);
        Assert.Throws<KeyNotFoundException>(() => model.ClipIndex("run"));
    }

    [Fact]
    public void ShippedModelIsAbout1_83MetersTallAndFacesPlusZ()
    {
        var model = Person();
        var top = model.Vertices.Max(v => v.PositionY);
        var bottom = model.Vertices.Min(v => v.PositionY);
        Assert.InRange(top - bottom, 1.7f, 1.9f);
        Assert.InRange(bottom, -0.01f, 0.1f);
        // The nose is the vertex farthest along +Z.
        var nose = model.Vertices.MaxBy(v => v.PositionZ);
        Assert.InRange(nose.PositionY, 1.6f, 1.8f);
        Assert.True(nose.PositionZ > 0.15f);
    }

    [Fact]
    public void VertexWeightsAreNormalizedAndJointsInRange()
    {
        var model = Person();
        foreach (var v in model.Vertices)
        {
            Assert.Equal(1f, v.Weight0 + v.Weight1 + v.Weight2 + v.Weight3, 1e-4f);
            for (var k = 0; k < 4; k++)
                Assert.True(((v.Joints >> (8 * k)) & 255) < model.JointCount);
        }
    }

    [Fact]
    public void RestPoseSkinsToIdentity()
    {
        var model = Person();
        // World matrix of each joint at rest times its inverse bind must be the identity.
        var world = new Matrix4x4[model.JointCount];
        for (var j = 0; j < model.JointCount; j++)
        {
            var local = Matrix4x4.CreateScale(model.RestScale[j]) * Matrix4x4.CreateFromQuaternion(model.RestRotation[j]) * Matrix4x4.CreateTranslation(model.RestTranslation[j]);
            world[j] = model.JointParents[j] < 0 ? local : local * world[model.JointParents[j]];
            var skin = model.InverseBind[j] * world[j];
            Assert.True(Matrix4x4.Identity.Equals(skin) || MaxDifference(skin, Matrix4x4.Identity) < 1e-5f, $"joint {j}");
        }
    }

    private static float MaxDifference(Matrix4x4 a, Matrix4x4 b) =>
        new[] { a.M11 - b.M11, a.M12 - b.M12, a.M13 - b.M13, a.M14 - b.M14, a.M21 - b.M21, a.M22 - b.M22, a.M23 - b.M23, a.M24 - b.M24, a.M31 - b.M31, a.M32 - b.M32, a.M33 - b.M33, a.M34 - b.M34, a.M41 - b.M41, a.M42 - b.M42, a.M43 - b.M43, a.M44 - b.M44 }
            .Max(Math.Abs);

    [Fact]
    public void ReaderRejectsGarbage()
    {
        Assert.Throws<FormatException>(() => GlbReader.Parse(new byte[64]));
        var truncated = File.ReadAllBytes(Path.Combine(RepoRoot.SampleAssets, "models", "person.glb")).AsSpan(0, 400).ToArray();
        Assert.Throws<FormatException>(() => GlbReader.Parse(truncated));
    }

    [Fact]
    public void PaletteHasOneFramePerSampleAndLoops()
    {
        var model = Person();
        var palette = AnimationPalette.Build(model, 30f);
        var idle = model.ClipIndex("idle");
        var walk = model.ClipIndex("walk");
        Assert.Equal(60, palette.FramesOf(idle));
        Assert.Equal(30, palette.FramesOf(walk));
        Assert.Equal(21, palette.FramesOf(model.ClipIndex("jog"))); // 0.7 s
        Assert.Equal(111, palette.FrameTotal);
        Assert.Equal(111 * 7, palette.Matrices.Length);

        palette.Locate(walk, 0.5 / 30.0, out var a, out var b, out var blend);
        Assert.Equal(palette.FramesOf(idle), a); // walk starts after idle
        Assert.Equal(a + 1, b);
        Assert.Equal(0.5f, blend, 1e-4f);

        // One full loop later: same frame; the last frame blends back into the first.
        palette.Locate(walk, 1.0 + 0.5 / 30.0, out var a2, out _, out _);
        Assert.Equal(a, a2);
        palette.Locate(walk, 29.5 / 30.0, out var last, out var wrapped, out _);
        Assert.Equal(palette.FramesOf(idle) + 29, last);
        Assert.Equal(palette.FramesOf(idle), wrapped);
        palette.Locate(walk, -5.0, out var clamped, out _, out _);
        Assert.Equal(palette.FramesOf(idle), clamped);
    }

    [Fact]
    public void WalkSwingsLegsInOppositeDirections()
    {
        var model = Person();
        var palette = AnimationPalette.Build(model, 30f);
        var walk = model.ClipIndex("walk");
        palette.Locate(walk, 0.25, out var frame, out _, out _); // quarter cycle: maximum swing
        var legL = model.JointNames.AsSpan().IndexOf("leg_l");
        var legR = model.JointNames.AsSpan().IndexOf("leg_r");
        var foot = new Vector3(0.1f, 0.05f, 0f);
        var l = Vector3.Transform(foot, palette.Matrices[frame * 7 + legL]);
        var r = Vector3.Transform(new Vector3(-0.1f, 0.05f, 0f), palette.Matrices[frame * 7 + legR]);
        Assert.True(Math.Abs(l.Z) > 0.25f, "left foot swings");
        Assert.True(Math.Sign(l.Z) == -Math.Sign(r.Z), "feet move in opposite directions");

        // The hips bob and the torso stays on the skeleton: the head never leaves the body by more than the bob.
        palette.Locate(walk, 0, out var rest, out _, out _);
        var head = model.JointNames.AsSpan().IndexOf("head");
        var moved = Vector3.Transform(new Vector3(0, 1.7f, 0), palette.Matrices[rest * 7 + head]);
        Assert.Equal(1.7f, moved.Y, 0.05f);
    }

    [Fact]
    public void MeshHeightScaleMatchesTheTileDiamond()
    {
        // Elevation 30 degrees: one meter of height covers cos(30) of the ground scale 32 * sqrt(2) pixels per tile.
        Assert.Equal(IsoProjection.MESH_HEIGHT_PX, MathF.Cos(MathF.PI / 6f) * 32f * MathF.Sqrt(2f), 1e-3f);
        // A unit step along x on the ground is (32, 16) pixels: (x - y) * 32 and (x + y) * 16 as in the vertex shader.
        var (sx, sy) = IsoProjection.ToScreen(1, 0, 0);
        Assert.Equal((32f, 16f), (sx, sy));
    }

    [Theory]
    [InlineData(1f, 0f, 0)]
    [InlineData(1f, 1f, 1)]
    [InlineData(0f, 1f, 2)]
    [InlineData(-1f, 1f, 3)]
    [InlineData(-1f, 0f, 4)]
    [InlineData(-1f, -1f, 5)]
    [InlineData(0f, -1f, 6)]
    [InlineData(1f, -1f, 7)]
    [InlineData(1f, 0.3f, 0)]
    [InlineData(0.3f, 1f, 2)]
    public void FacingSnapsToEightDirections(float x, float y, int expected)
    {
        Assert.Equal(expected, Facing8.FromIntent(x, y, 6));
    }

    [Fact]
    public void FacingKeepsCurrentWhenIdleAndYawMatchesDirection()
    {
        Assert.Equal(3, Facing8.FromIntent(0, 0, 3));
        Assert.Equal(0f, ModelInstanceBuilder.YawOf(0), 1e-6f);
        Assert.Equal(MathF.PI / 2, ModelInstanceBuilder.YawOf(2), 1e-5f);
        Assert.Equal(MathF.PI, MathF.Abs(ModelInstanceBuilder.YawOf(4)), 1e-5f);
        Assert.Equal(-MathF.PI / 4, ModelInstanceBuilder.YawOf(7), 1e-5f);
    }

    [Fact]
    public void BuilderPlacesInterpolatesAndCulls()
    {
        var model = Person();
        var palette = AnimationPalette.Build(model, 30f);
        var anims = AnimationSet.Parse("""{ "schema": 1, "clips": [ { "name": "person_idle", "fps": 1, "frames": ["a"], "modelClip": "idle" }, { "name": "person_walk", "fps": 5, "frames": ["a"], "modelClip": "walk", "refSpeed": 1.5 } ] }""", "animations.json", EntitySimulation.TICK_RATE);
        var store = new EntityStore(8);
        var id = TestDefs.Create(store, TestDefs.Person, 10.5f, 10.5f, 0, TestDefs.WalkSpeed);
        store.PrevX[id.Index] = 10.5f;
        store.X[id.Index] = 11.5f;
        store.Facing[id.Index] = 2;
        store.Clip[id.Index] = 1; // walk
        store.PrevAnimTime[id.Index] = 0.5f;
        store.AnimTime[id.Index] = 0.55f;
        var builder = new ModelInstanceBuilder(store, TestDefs.Registry, anims, model, palette);
        var output = new ModelInstance[4];

        var count = builder.Build(output, 0.5f, -1e5f, -1e5f, 2e5f, 2e5f, 7, out var total);

        Assert.Equal(1, count);
        Assert.Equal(1, total);
        var (sx, sy) = IsoProjection.ToScreen(11.0f, 10.5f, 0);
        Assert.Equal(sx, output[0].BaseX, 1e-3f);
        Assert.Equal(sy, output[0].BaseY, 1e-3f);
        Assert.Equal(MathF.PI / 2, output[0].Yaw, 1e-5f);
        // Time halfway between the last two ticks' clip times: 0.525 s into the walk clip.
        palette.Locate(model.ClipIndex("walk"), 0.525, out var a, out var b, out var blend);
        Assert.Equal((uint)a, output[0].FrameA);
        Assert.Equal((uint)b, output[0].FrameB);
        Assert.Equal(blend, output[0].Blend, 1e-4f);
        // Depth sorts by the containing tile like sprites do.
        var tileDepth = IsoProjection.DepthKey(11, 10, 0, 8);
        Assert.InRange(output[0].Depth, tileDepth, tileDepth + 6f);

        Assert.Equal(0, builder.Build(output, 0.5f, 90000f, 90000f, 100f, 100f, 7, out total));
        Assert.Equal(0, total);
    }

    [Fact]
    public void BuilderNeedsAModelClipForEveryAnimation()
    {
        var model = Person();
        var palette = AnimationPalette.Build(model, 30f);
        var anims = AnimationSet.Parse("""{ "schema": 1, "clips": [ { "name": "a", "fps": 1, "frames": ["x"] } ] }""", "animations.json", EntitySimulation.TICK_RATE);
        Assert.Throws<InvalidOperationException>(() => new ModelInstanceBuilder(new EntityStore(1), TestDefs.Registry, anims, model, palette));
        var wrong = AnimationSet.Parse("""{ "schema": 1, "clips": [ { "name": "a", "fps": 1, "frames": ["x"], "modelClip": "fly" } ] }""", "animations.json", EntitySimulation.TICK_RATE);
        Assert.Throws<KeyNotFoundException>(() => new ModelInstanceBuilder(new EntityStore(1), TestDefs.Registry, wrong, model, palette));
    }

    [Fact]
    public void ShippedAnimationFileMapsToShippedModelClips()
    {
        var anims = AnimationSet.Parse(File.ReadAllText(Path.Combine(RepoRoot.SampleAssets, "defs", "animations.json")), "animations.json", EntitySimulation.TICK_RATE);
        var model = Person();
        var palette = AnimationPalette.Build(model, 30f);
        _ = new ModelInstanceBuilder(new EntityStore(1), TestDefs.Registry, anims, model, palette);
        Assert.Equal(1.5f, anims[anims.IndexOf("person_walk")].RefSpeed);
    }
}
