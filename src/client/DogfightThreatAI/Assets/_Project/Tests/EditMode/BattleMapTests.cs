using System.Linq;
using System.Reflection;
using DogfightThreatAI.Core.Math;
using DogfightThreatAI.Gameplay.Combat;
using DogfightThreatAI.Gameplay.Config;
using DogfightThreatAI.Gameplay.View;
using DogfightThreatAI.Gameplay.World;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace DogfightThreatAI.Tests.EditMode
{
    public sealed class BattleMapTests
    {
        const string MapPath = "Assets/_Project/Settings/Maps/RiverValley.asset";

        [TestCase(1)]
        [TestCase(2)]
        public void RiverSurfaceHasNoAtlasLinesDuringCameraMovement(int samples)
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
            {
                Assert.Ignore("Requires a graphics device for actual tile sampling.");
            }
            // 用原图集的纯水面填满视口，任何异色像素都意味着采到了图集邻格或底色。
            var map = Object.Instantiate(AssetDatabase.LoadAssetAtPath<BattleMapData>(MapPath));
            var go = new GameObject("Water sample");
            var cam = new GameObject("Water camera").AddComponent<Camera>();
            var oldTarget = RenderTexture.active;
            var readback = new Texture2D(640, 345, TextureFormat.RGBA32, false);
            RenderTexture target = null;
            try
            {
                var fields = new SerializedObject(map);
                var palette = fields.FindProperty("palette");
                var water = map.Palette[42];
                for (int i = 0; i < palette.arraySize; i++)
                {
                    palette.GetArrayElementAtIndex(i).objectReferenceValue = water;
                }
                fields.ApplyModifiedPropertiesWithoutUndo();
                cam.enabled = false;
                cam.orthographic = true;
                cam.orthographicSize = 5f;
                cam.allowMSAA = samples > 1;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = Color.magenta;
                cam.transform.position = Vector3.back * 10;
                var view = go.AddComponent<BattleMapView>();
                fields = new SerializedObject(view);
                fields.FindProperty("map").objectReferenceValue = map;
                fields.FindProperty("targetCamera").objectReferenceValue = cam;
                fields.ApplyModifiedPropertiesWithoutUndo();
                view.Rebuild();
                target = new RenderTexture(readback.width, readback.height, 24)
                {
                    antiAliasing = samples
                };
                cam.targetTexture = target;
                foreach (float offset in new[] { .013f, .022f, .25f, .5f, 8.017f })
                {
                    cam.transform.position = new Vector3(offset, -offset, -10f);
                    view.RefreshVisibleTiles();
                    cam.Render();
                    RenderTexture.active = target;
                    readback.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                    var pixels = readback.GetPixels32();
                    var reference = pixels[pixels.Length / 2];
                    Assert.That(reference.g, Is.GreaterThan(200), "Water must be visible");
                    Assert.That(pixels.Count(c => !c.Equals(reference)), Is.Zero, "Camera offset " + offset);
                }
            }
            finally
            {
                RenderTexture.active = oldTarget;
                cam.targetTexture = null;
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(cam.gameObject);
                Object.DestroyImmediate(target);
                Object.DestroyImmediate(readback);
                Object.DestroyImmediate(map);
            }
        }

        [Test]
        public void ChartUsesMapDimensionsAndTileScale()
        {
            var map = ScriptableObject.CreateInstance<BattleMapData>();
            try
            {
                var fields = new SerializedObject(map);
                fields.FindProperty("width").intValue = 120;
                fields.FindProperty("height").intValue = 80;
                fields.FindProperty("tileWorldSize").floatValue = .25f;
                fields.ApplyModifiedPropertiesWithoutUndo();
                var chart = new PatrolHudPresenter(map.Arena);
                Assert.That(chart.ChartPosition(new Vec2(-15, -10)), Is.EqualTo(Vector2.zero));
                Assert.That(chart.ChartPosition(new Vec2(15, 10)), Is.EqualTo(Vector2.one));
                Assert.That(chart.ChartPosition(Vec2.Zero), Is.EqualTo(Vector2.one * .5f));
            }
            finally
            {
                Object.DestroyImmediate(map);
            }
        }

        [Test]
        public void ChartSupportsOffsetBoundsAndNearbyEcho()
        {
            var chart = new PatrolHudPresenter(new Bounds2D(new Vec2(1, 2), new Vec2(5, 10)));
            Assert.That(chart.ChartPosition(new Vec2(4, 4)), Is.EqualTo(new Vector2(.75f, .25f)));
            Assert.That(PatrolHudPresenter.Echo(Vec2.Zero), Does.Contain("附近"));
            Assert.That(PatrolHudPresenter.Bearing(new Vec2(-8, 8)), Is.EqualTo("西北"));
        }

        [Test]
        public void RiverValley_AllCellsHaveValidSprites_AndMatchExistingArena()
        {
            var map = AssetDatabase.LoadAssetAtPath<BattleMapData>(MapPath);
            Assert.That(map, Is.Not.Null);
            Assert.That(map.IsValid, Is.True);
            Assert.That(map.WorldSize, Is.EqualTo(new Vector2(400, 300)));
            var bytes = map.Layout.bytes;
            foreach (int index in bytes.Distinct())
            {
                Assert.That(index, Is.LessThan(map.Palette.Length));
                Assert.That(map.Palette[index], Is.Not.Null, "Missing tile " + index);
                Assert.That(map.Palette[index].pixelsPerUnit, Is.EqualTo(32));
                Assert.That(map.Palette[index].texture.filterMode, Is.EqualTo(FilterMode.Point));
            }
            Assert.That(bytes, Does.Contain((byte)42), "River");
            Assert.That(bytes, Does.Contain((byte)109), "Farmland");
            Assert.That(bytes, Does.Contain((byte)72), "Village");
        }

        [Test]
        public void MapStreaming_CoversCameraAtSpawnChunkCrossingsAndWorldCorners()
        {
            var go = new GameObject("Map streaming test");
            var cameraObject = new GameObject("Map test camera", typeof(Camera));
            try
            {
                var cam = cameraObject.GetComponent<Camera>();
                cam.orthographic = true;
                cam.orthographicSize = 5;
                cam.aspect = 16f / 9f;
                var view = go.AddComponent<BattleMapView>();
                var fields = new SerializedObject(view);
                fields.FindProperty("map").objectReferenceValue = AssetDatabase.LoadAssetAtPath<BattleMapData>(MapPath);
                fields.FindProperty("targetCamera").objectReferenceValue = cam;
                fields.ApplyModifiedPropertiesWithoutUndo();
                view.Rebuild();
                var positions = new[] { Vector2.zero, new Vector2(8, 12), new Vector2(16, 16),
                    new Vector2(-191, -145), new Vector2(191, -145),
                    new Vector2(-191, 145), new Vector2(191, 145), Vector2.zero };
                foreach (var position in positions)
                {
                    cameraObject.transform.position = new Vector3(position.x, position.y, -10);
                    view.RefreshVisibleTiles();
                    var chunks = view.GetComponentsInChildren<Tilemap>();
                    Assert.That(view.LoadedChunkCount, Is.InRange(1, 9));
                    Assert.That(chunks.Length, Is.EqualTo(view.LoadedChunkCount));
                    for (float y = -4.9f; y <= 4.9f; y += .48f)
                    {
                        for (float x = -8.8f; x <= 8.8f; x += .48f)
                        {
                            var world = new Vector3(position.x + x, position.y + y);
                            Assert.That(chunks.Any(chunk => chunk.HasTile(chunk.WorldToCell(world))), Is.True,
                                "Uncovered map at " + world);
                        }
                    }
                    Assert.That(go.GetComponentsInChildren<TilemapCollider2D>(), Is.Empty);
                    Assert.That(chunks.All(c => c.GetComponent<TilemapRenderer>().sortingOrder < 0), Is.True);
                }
                view.enabled = false;
                Assert.That(go.transform.childCount, Is.Zero, "Generated chunks must be cleaned up");
            }
            finally
            {
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(cameraObject);
            }
        }

        [Test]
        public void MapStreaming_CoversExpandedCameraCornersWithFiniteNonCollidingEdgePadding()
        {
            var go = new GameObject("Expanded camera map test");
            var cameraObject = new GameObject("Expanded map camera", typeof(Camera), typeof(CameraFollow));
            try
            {
                var map = AssetDatabase.LoadAssetAtPath<BattleMapData>(MapPath);
                var originalLayout = map.Layout.bytes;
                var cam = cameraObject.GetComponent<Camera>();
                cam.orthographic = true;
                cam.orthographicSize = 5;
                cam.aspect = 16f / 9f;
                var follow = cameraObject.GetComponent<CameraFollow>();
                follow.SetWorldHalfSize(new Vector2(201.2f, 151.2f));
                var clamp = typeof(CameraFollow).GetMethod(
                    "ClampInsideWorld",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.That(clamp, Is.Not.Null);

                var view = go.AddComponent<BattleMapView>();
                var fields = new SerializedObject(view);
                fields.FindProperty("map").objectReferenceValue = map;
                fields.FindProperty("targetCamera").objectReferenceValue = cam;
                fields.ApplyModifiedPropertiesWithoutUndo();
                view.Rebuild();

                foreach (int sideY in new[] { -1, 1 })
                {
                    foreach (int sideX in new[] { -1, 1 })
                    {
                        // Use the real follow clamp at the physical arena corner, then sample the full viewport.
                        cameraObject.transform.position = (Vector3)clamp.Invoke(follow,
                            new object[] { new Vector3(sideX * 200f, sideY * 150f, -10f) });
                        view.RefreshVisibleTiles();
                        var chunks = view.GetComponentsInChildren<Tilemap>();
                        Assert.That(view.LoadedChunkCount, Is.InRange(1, 9));
                        Assert.That(chunks.Length, Is.EqualTo(view.LoadedChunkCount));
                        for (int y = 0; y <= 24; y++)
                        {
                            for (int x = 0; x <= 40; x++)
                            {
                                var world = cam.ViewportToWorldPoint(new Vector3(x / 40f, y / 24f, 10f));
                                Assert.That(chunks.Any(chunk => chunk.HasTile(chunk.WorldToCell(world))), Is.True,
                                    "Expanded camera exposes an uncovered map edge at " + world);
                            }
                        }
                        var edge = new Vector3(sideX * 199.75f, sideY * 149.75f);
                        var padding = new Vector3(sideX * 201.75f, sideY * 151.75f);
                        var edgeTile = chunks.Select(chunk => chunk.GetTile<Tile>(chunk.WorldToCell(edge))).First(tile => tile != null);
                        var paddingTile = chunks.Select(chunk => chunk.GetTile<Tile>(chunk.WorldToCell(padding))).FirstOrDefault(tile => tile != null);
                        Assert.That(paddingTile, Is.Not.Null, "All four padding cells must be drawn.");
                        Assert.That(
                            paddingTile.sprite,
                            Is.EqualTo(edgeTile.sprite),
                            "Padding must repeat the nearest edge terrain.");
                        foreach (var outside in new[] {
                            new Vector3(sideX * 202.01f, sideY * 151.75f),
                            new Vector3(sideX * 201.75f, sideY * 152.01f) })
                        {
                            Assert.That(chunks.Any(chunk => chunk.HasTile(chunk.WorldToCell(outside))), Is.False,
                                                        "Visual padding must stop after four cells at " + outside);
                        }
                        Assert.That(go.GetComponentsInChildren<Collider2D>(), Is.Empty);
                        Assert.That(chunks.SelectMany(chunk => chunk.GetUsedTilesCount() == 0
                            ? new TileBase[0] : chunk.GetTilesBlock(chunk.cellBounds)).OfType<Tile>()
                            .All(tile => tile.colliderType == Tile.ColliderType.None), Is.True);
                    }
                }
                Assert.That(map.WorldSize, Is.EqualTo(new Vector2(400, 300)));
                Assert.That(
                    map.Layout.bytes,
                    Is.EqualTo(originalLayout),
                    "Visual padding must not change the source map.");
            }
            finally
            {
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(cameraObject);
            }
        }
    }
}
