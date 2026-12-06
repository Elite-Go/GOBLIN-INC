using System.Collections;
using System.Collections.Generic;
using NavMeshPlus.Components;
using UnityEngine;
using UnityEngine.Tilemaps;

public class MapGenerator : MonoBehaviour
{
    [Header("Seed & Map Size")]
    public int seed;
    public bool randomizeSeedOnStart = true;
    public int mapWidth = 80;
    public int mapHeight = 50;

    [Header("Island Count & Shape")]
    [Range(1, 10)] public int minIslandCount = 3;
    [Range(1, 10)] public int maxIslandCount = 5;
    public float minIslandRadius = 5f;
    public float maxIslandRadius = 10f;
    public float minIslandSpacing = 18f;
    [Range(0f, 1f)] public float shapeNoiseStrength = 0.35f;
    public float noiseScale = 0.12f;

    [Header("Tilemap & RuleTile")]
    public Tilemap targetTilemap;
    public TileBase groundRuleTile;

    [Header("NavMeshPlus")]
    public NavMeshSurface navigationSurface;
    [Min(1)] public int columnsPerFrame = 4;

    private bool isGenerating;
    private Coroutine activeGenerationRoutine;

    private void Start()
    {
        if (randomizeSeedOnStart && seed == 0)
        {
            seed = Random.Range(1, 1000000);
        }

        RequestGenerateMap();
    }

    private void Update()
    {
        if (Input.GetKeyDown(KeyCode.Space) && !isGenerating)
        {
            if (randomizeSeedOnStart)
            {
                seed = Random.Range(1, 1000000);
            }

            RequestGenerateMap();
        }
    }

    public void RequestGenerateMap()
    {
        if (isGenerating)
        {
            return;
        }

        if (activeGenerationRoutine != null)
        {
            StopCoroutine(activeGenerationRoutine);
        }

        activeGenerationRoutine = StartCoroutine(GenerateMapRoutine());
    }

    private IEnumerator GenerateMapRoutine()
    {
        if (targetTilemap == null || groundRuleTile == null)
        {
            Debug.LogWarning("MapGenerator: targetTilemap 또는 groundRuleTile이 할당되지 않았습니다.");
            yield break;
        }

        isGenerating = true;

        try
        {
            targetTilemap.ClearAllTiles();

            System.Random prng = new System.Random(seed);
            float offsetX = prng.Next(-10000, 10000);
            float offsetY = prng.Next(-10000, 10000);

            int clampedMin = Mathf.Min(minIslandCount, maxIslandCount);
            int clampedMax = Mathf.Max(minIslandCount, maxIslandCount);
            int targetIslandCount = prng.Next(clampedMin, clampedMax + 1);

            List<IslandData> islands = GenerateIslandCenters(prng, targetIslandCount);
            HashSet<Vector2Int> islandTiles = new HashSet<Vector2Int>();

            int halfWidth = mapWidth / 2;
            int halfHeight = mapHeight / 2;
            int processedColumns = 0;

            for (int x = -halfWidth; x <= halfWidth; x++)
            {
                for (int y = -halfHeight; y <= halfHeight; y++)
                {
                    if (IsInsideAnyIsland(x, y, islands, offsetX, offsetY))
                    {
                        islandTiles.Add(new Vector2Int(x, y));
                    }
                }

                processedColumns++;
                if (processedColumns % columnsPerFrame == 0)
                {
                    yield return null;
                }
            }

            foreach (Vector2Int pos in islandTiles)
            {
                targetTilemap.SetTile(new Vector3Int(pos.x, pos.y, 0), groundRuleTile);
            }

            targetTilemap.RefreshAllTiles();
            targetTilemap.CompressBounds();

            yield return null;
            Physics2D.SyncTransforms();
            yield return new WaitForFixedUpdate();

            BakeNavigationSurface();
        }
        finally
        {
            isGenerating = false;
            activeGenerationRoutine = null;
        }
    }

    private void BakeNavigationSurface()
    {
        if (navigationSurface == null)
        {
            Debug.LogWarning("MapGenerator: navigationSurface가 할당되지 않아 NavMesh Bake를 건너뜁니다.");
            return;
        }

        navigationSurface.BuildNavMesh();
    }

    private List<IslandData> GenerateIslandCenters(System.Random prng, int count)
    {
        List<IslandData> centers = new List<IslandData>();
        int margin = Mathf.CeilToInt(maxIslandRadius) + 2;
        int maxX = Mathf.Max(1, mapWidth / 2 - margin);
        int maxY = Mathf.Max(1, mapHeight / 2 - margin);

        int maxAttempts = 200;
        int attempts = 0;

        while (centers.Count < count && attempts < maxAttempts)
        {
            attempts++;
            float cx = prng.Next(-maxX, maxX + 1);
            float cy = prng.Next(-maxY, maxY + 1);
            float radius = Mathf.Lerp(minIslandRadius, maxIslandRadius, (float)prng.NextDouble());

            bool tooClose = false;
            foreach (IslandData existing in centers)
            {
                float dist = Vector2.Distance(new Vector2(cx, cy), existing.center);
                float requiredDist = Mathf.Max(minIslandSpacing, existing.radius + radius + 3f);
                if (dist < requiredDist)
                {
                    tooClose = true;
                    break;
                }
            }

            if (!tooClose)
            {
                centers.Add(new IslandData(new Vector2(cx, cy), radius));
            }
        }

        return centers;
    }

    private bool IsInsideAnyIsland(int x, int y, List<IslandData> islands, float offsetX, float offsetY)
    {
        for (int i = 0; i < islands.Count; i++)
        {
            IslandData island = islands[i];
            float dist = Vector2.Distance(new Vector2(x, y), island.center);

            float sampleX = (x + offsetX) * noiseScale;
            float sampleY = (y + offsetY) * noiseScale;
            float noise = Mathf.PerlinNoise(sampleX, sampleY);

            float angleFactor = (noise * 2f - 1f) * island.radius * shapeNoiseStrength;
            float effectiveRadius = island.radius + angleFactor;

            if (dist <= effectiveRadius)
            {
                return true;
            }
        }

        return false;
    }

    private struct IslandData
    {
        public Vector2 center;
        public float radius;

        public IslandData(Vector2 center, float radius)
        {
            this.center = center;
            this.radius = radius;
        }
    }
}