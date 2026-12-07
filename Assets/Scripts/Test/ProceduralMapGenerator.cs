using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Tilemaps;
using NavMeshPlus.Components;

public class ProceduralMapGenerator : MonoBehaviour
{
    [Header("Grid & Seed")]
    [Min(24)] public int width = 120;
    [Min(24)] public int height = 80;
    public float cellSize = 1f;
    public int seed = 20261207;
    public bool randomizeSeedOnGenerate = false;
    public bool generateOnStart = true;

    [Header("Aspect & 2x3 Tile Block Rule")]
    [Min(1)] public int blockWidth = 2;
    [Min(1)] public int blockHeight = 3;
    [Range(0.4f, 1.5f)] public float visualVerticalScale = 0.72f;

    [Header("Graph Layout")]
    [Min(3)] public int nodeCount = 12;
    public float minNodeDistance = 16f;
    public float maxNodeDistance = 28f;
    [Range(0f, 0.5f)] public float extraLoopChance = 0.2f;

    [Header("Organic Shaping & Edge Anti-Clip")]
    [Min(4)] public int edgeSafeMargin = 18;
    public float warpNoiseScale = 0.045f;
    public float warpStrength = 12f;
    public float detailNoiseScale = 0.14f;
    public float detailNoiseStrength = 3.5f;

    [Header("Optional Holes")]
    [Range(0f, 0.5f)] public float holeChance = 0f;
    public float holeNoiseScale = 0.1f;
    [Range(0.5f, 0.9f)] public float holeThreshold = 0.72f;

    [Header("Biomes & Landmarks")]
    public List<BiomeProfile> biomeProfiles = new List<BiomeProfile>
    {
        new BiomeProfile { biomeType = BiomeType.Grassland, baseColor = new Color(0.72f, 0.56f, 0.38f), radiusScale = 1.1f },
        new BiomeProfile { biomeType = BiomeType.ForestSwamp, baseColor = new Color(0.36f, 0.26f, 0.20f), radiusScale = 1.0f },
        new BiomeProfile { biomeType = BiomeType.RockyWasteland, baseColor = new Color(0.45f, 0.42f, 0.38f), radiusScale = 0.95f }
    };

    [Header("Tilemap & Navigation Surface")]
    public Tilemap groundTilemap;
    public TileBase groundRuleTile;
    public TileBase shoreRuleTile;
    public Renderer previewQuadRenderer;
    [Tooltip("맵 생성 완료 후 구울 Navigation Surface(NavMeshSurface)")]
    public NavMeshSurface navigationSurface;
    public bool bakeNavigationSurfaceOnComplete = true;

    public bool IsGenerating { get; private set; }
    public event Action OnMapGenerationCompleted;

    private BiomeType[,] _biomes;
    private CellFlag[,] _flags;
    private readonly List<MapNode> _nodes = new List<MapNode>();
    private readonly List<SetPieceSpawn> _setPieces = new List<SetPieceSpawn>();
    private Texture2D _previewTexture;
    private CancellationTokenSource _cts;

    private struct GenerationSnapshot
    {
        public int width;
        public int height;
        public int seed;
        public Vector2 noiseOffset;
        public int nodeCount;
        public float minNodeDistance;
        public float maxNodeDistance;
        public float extraLoopChance;
        public int edgeSafeMargin;
        public float warpNoiseScale;
        public float warpStrength;
        public float detailNoiseScale;
        public float detailNoiseStrength;
        public float holeChance;
        public float holeNoiseScale;
        public float holeThreshold;
        public int blockWidth;
        public int blockHeight;
        public float cellSize;
        public float visualVerticalScale;
        public List<BiomeProfileData> biomes;
    }

    private struct BiomeProfileData
    {
        public BiomeType biomeType;
        public float radiusScale;
    }

    private struct MapCalculationResult
    {
        public BiomeType[,] biomes;
        public CellFlag[,] flags;
        public List<MapNode> nodes;
        public List<Vector2Int> setPieceCells;
        public List<string> setPieceIds;
    }

    public IReadOnlyList<MapNode> Nodes => _nodes;
    public IReadOnlyList<SetPieceSpawn> SetPieces => _setPieces;

    private void Start()
    {
        if (generateOnStart)
        {
            GenerateMapAsync();
        }
    }

    private void OnDestroy()
    {
        CancelGeneration();
    }

    public void CancelGeneration()
    {
        if (_cts == null) return;
        _cts.Cancel();
        _cts.Dispose();
        _cts = null;
    }

    [ContextMenu("Generate Map Async")]
    public async void GenerateMapAsync()
    {
        try
        {
            await RunGenerateMapAsync();
        }
        catch (OperationCanceledException)
        {
            // 취소된 생성 작업은 정상 종료 처리
        }
        catch (Exception ex)
        {
            Debug.LogError("[ProceduralMapGenerator] 비동기 맵 생성 실패: " + ex);
        }
    }

    public async Task RunGenerateMapAsync(CancellationToken externalToken = default)
    {
        if (IsGenerating)
        {
            CancelGeneration();
        }

        _cts = externalToken.CanBeCanceled
            ? CancellationTokenSource.CreateLinkedTokenSource(externalToken)
            : new CancellationTokenSource();

        CancellationToken token = _cts.Token;
        IsGenerating = true;

        try
        {
            if (randomizeSeedOnGenerate)
                seed = Environment.TickCount;

            var rng = new System.Random(seed);
            Vector2 noiseOffset = new Vector2(
                (float)(rng.NextDouble() * 10000.0),
                (float)(rng.NextDouble() * 10000.0)
            );

            GenerationSnapshot snapshot = CaptureSnapshot(seed, noiseOffset);

            MapCalculationResult result = await Task.Run(() => CalculateMapData(snapshot, token), token);
            token.ThrowIfCancellationRequested();

            _biomes = result.biomes;
            _flags = result.flags;

            _nodes.Clear();
            _nodes.AddRange(result.nodes);

            _setPieces.Clear();
            for (int i = 0; i < result.setPieceCells.Count; i++)
            {
                Vector2Int cell = result.setPieceCells[i];
                _setPieces.Add(new SetPieceSpawn
                {
                    id = result.setPieceIds[i],
                    gridPos = cell,
                    worldPos = GridToWorld(cell.x, cell.y)
                });
            }

            UpdatePreviewTexture();
            ApplyToTilemap();
            token.ThrowIfCancellationRequested();

            await Task.Yield();
            token.ThrowIfCancellationRequested();

            if (bakeNavigationSurfaceOnComplete)
            {
                BakeNavigationSurface();
            }

            Action completed = OnMapGenerationCompleted;
            if (completed != null)
            {
                completed.Invoke();
            }
        }
        finally
        {
            IsGenerating = false;
        }
    }

    [ContextMenu("Bake Navigation Surface")]
    public void BakeNavigationSurface()
    {
        if (navigationSurface == null)
        {
            navigationSurface = GetComponent<NavMeshSurface>();
        }

        if (navigationSurface == null)
        {
            Debug.LogWarning("[ProceduralMapGenerator] NavigationSurface가 할당되어 있지 않습니다.");
            return;
        }

        Physics2D.SyncTransforms();
        navigationSurface.BuildNavMesh();
        Debug.Log("[ProceduralMapGenerator] NavigationSurface BuildNavMesh 완료");
    }

    private GenerationSnapshot CaptureSnapshot(int activeSeed, Vector2 noiseOffset)
    {
        var list = new List<BiomeProfileData>(biomeProfiles.Count);
        for (int i = 0; i < biomeProfiles.Count; i++)
        {
            list.Add(new BiomeProfileData
            {
                biomeType = biomeProfiles[i].biomeType,
                radiusScale = biomeProfiles[i].radiusScale
            });
        }

        if (list.Count == 0)
        {
            list.Add(new BiomeProfileData { biomeType = BiomeType.Grassland, radiusScale = 1f });
        }

        return new GenerationSnapshot
        {
            width = width,
            height = height,
            seed = activeSeed,
            noiseOffset = noiseOffset,
            nodeCount = nodeCount,
            minNodeDistance = minNodeDistance,
            maxNodeDistance = maxNodeDistance,
            extraLoopChance = extraLoopChance,
            edgeSafeMargin = edgeSafeMargin,
            warpNoiseScale = warpNoiseScale,
            warpStrength = warpStrength,
            detailNoiseScale = detailNoiseScale,
            detailNoiseStrength = detailNoiseStrength,
            holeChance = holeChance,
            holeNoiseScale = holeNoiseScale,
            holeThreshold = holeThreshold,
            blockWidth = blockWidth,
            blockHeight = blockHeight,
            cellSize = cellSize,
            visualVerticalScale = visualVerticalScale,
            biomes = list
        };
    }

    private static MapCalculationResult CalculateMapData(GenerationSnapshot s, CancellationToken token)
    {
        var rng = new System.Random(s.seed);
        var biomes = new BiomeType[s.width, s.height];
        var flags = new CellFlag[s.width, s.height];
        var nodes = new List<MapNode>(s.nodeCount);

        BuildNodeGraphPure(s, rng, nodes);
        token.ThrowIfCancellationRequested();

        RasterizeBiomesAndHolesPure(s, nodes, biomes, flags, token);
        token.ThrowIfCancellationRequested();

        ComputeBoundaryFlagsPure(s.width, s.height, biomes, flags);
        token.ThrowIfCancellationRequested();

        List<Vector2Int> setPieceCells;
        List<string> setPieceIds;
        PlaceSetPiecesPure(s.width, s.height, nodes, flags, out setPieceCells, out setPieceIds);

        return new MapCalculationResult
        {
            biomes = biomes,
            flags = flags,
            nodes = nodes,
            setPieceCells = setPieceCells,
            setPieceIds = setPieceIds
        };
    }

    private static void BuildNodeGraphPure(GenerationSnapshot s, System.Random rng, List<MapNode> nodes)
    {
        Vector2 center = new Vector2(s.width * 0.5f, s.height * 0.5f);
        BiomeType startBiome = s.biomes[rng.Next(s.biomes.Count)].biomeType;
        nodes.Add(new MapNode(0, center, 15f, startBiome, isHub: true));

        float safeMargin = Mathf.Max(s.edgeSafeMargin, s.warpStrength + s.detailNoiseStrength + 8f);

        int guard = 0;
        while (nodes.Count < s.nodeCount && guard < s.nodeCount * 50)
        {
            guard++;
            MapNode parent = nodes[rng.Next(nodes.Count)];
            float angle = (float)(rng.NextDouble() * Math.PI * 2.0);
            float dist = s.minNodeDistance + (float)(rng.NextDouble() * (s.maxNodeDistance - s.minNodeDistance));

            Vector2 candidatePos = parent.position + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * dist;

            if (candidatePos.x < safeMargin || candidatePos.x > s.width - safeMargin ||
                candidatePos.y < safeMargin || candidatePos.y > s.height - safeMargin)
                continue;

            bool tooClose = false;
            for (int i = 0; i < nodes.Count; i++)
            {
                if (Vector2.Distance(nodes[i].position, candidatePos) < s.minNodeDistance * 0.72f)
                {
                    tooClose = true;
                    break;
                }
            }
            if (tooClose) continue;

            BiomeProfileData nextProfile = PickNeighborBiomePure(s.biomes, rng, parent.biome);
            float radius = dist * 0.68f * nextProfile.radiusScale;

            float maxAllowedX = Mathf.Min(candidatePos.x - safeMargin * 0.5f, (s.width - safeMargin * 0.5f) - candidatePos.x);
            float maxAllowedY = Mathf.Min(candidatePos.y - safeMargin * 0.5f, (s.height - safeMargin * 0.5f) - candidatePos.y);
            float maxAllowedRadius = Mathf.Max(6f, Mathf.Min(maxAllowedX, maxAllowedY));
            radius = Mathf.Min(radius, maxAllowedRadius);

            var newNode = new MapNode(nodes.Count, candidatePos, radius, nextProfile.biomeType);
            ConnectNodes(parent, newNode);
            nodes.Add(newNode);
        }

        for (int i = 0; i < nodes.Count; i++)
        {
            for (int j = i + 2; j < nodes.Count; j++)
            {
                if (rng.NextDouble() > s.extraLoopChance) continue;
                float d = Vector2.Distance(nodes[i].position, nodes[j].position);
                if (d <= s.maxNodeDistance * 1.15f)
                {
                    ConnectNodes(nodes[i], nodes[j]);
                }
            }
        }
    }

    private static void RasterizeBiomesAndHolesPure(
        GenerationSnapshot s,
        List<MapNode> nodes,
        BiomeType[,] biomes,
        CellFlag[,] flags,
        CancellationToken token)
    {
        float bwWorld = Mathf.Max(1, s.blockWidth) * s.cellSize;
        float bhWorld = Mathf.Max(1, s.blockHeight) * s.cellSize * s.visualVerticalScale;
        float aspectRatioY = bhWorld / Mathf.Max(0.0001f, bwWorld);

        for (int y = 0; y < s.height; y++)
        {
            if ((y & 15) == 0)
            {
                token.ThrowIfCancellationRequested();
            }

            for (int x = 0; x < s.width; x++)
            {
                if (x == 0 || x == s.width - 1 || y == 0 || y == s.height - 1)
                {
                    biomes[x, y] = BiomeType.None;
                    continue;
                }

                float wx = (Mathf.PerlinNoise(x * s.warpNoiseScale + s.noiseOffset.x, y * s.warpNoiseScale + s.noiseOffset.y) - 0.5f) * 2f * s.warpStrength
                         + (Mathf.PerlinNoise(x * s.detailNoiseScale + s.noiseOffset.x + 91f, y * s.detailNoiseScale + s.noiseOffset.y + 47f) - 0.5f) * 2f * s.detailNoiseStrength;
                float wy = (Mathf.PerlinNoise(x * s.warpNoiseScale + s.noiseOffset.x + 137f, y * s.warpNoiseScale + s.noiseOffset.y + 293f) - 0.5f) * 2f * s.warpStrength
                         + (Mathf.PerlinNoise(x * s.detailNoiseScale + s.noiseOffset.x + 211f, y * s.detailNoiseScale + s.noiseOffset.y + 389f) - 0.5f) * 2f * s.detailNoiseStrength;

                Vector2 warpedPos = new Vector2(x + wx, (y + wy) * aspectRatioY);

                BiomeType bestBiome = BiomeType.None;
                float bestInfluence = float.MaxValue;

                for (int i = 0; i < nodes.Count; i++)
                {
                    MapNode node = nodes[i];
                    Vector2 scaledNodePos = new Vector2(node.position.x, node.position.y * aspectRatioY);
                    float distToNode = Vector2.Distance(warpedPos, scaledNodePos);
                    float normalizedDist = distToNode / Mathf.Max(1f, node.radius);

                    if (normalizedDist < bestInfluence)
                    {
                        bestInfluence = normalizedDist;
                        bestBiome = node.biome;
                    }

                    for (int c = 0; c < node.connectedNodeIds.Count; c++)
                    {
                        int targetId = node.connectedNodeIds[c];
                        if (targetId <= node.id) continue;

                        MapNode other = nodes[targetId];
                        Vector2 scaledOtherPos = new Vector2(other.position.x, other.position.y * aspectRatioY);
                        float segDist = DistanceToSegment(warpedPos, scaledNodePos, scaledOtherPos);
                        float corridorRadius = Mathf.Min(node.radius, other.radius) * 0.62f;
                        float corridorNorm = segDist / Mathf.Max(1f, corridorRadius);

                        if (corridorNorm < bestInfluence)
                        {
                            bestInfluence = corridorNorm;
                            bestBiome = corridorNorm < 0.5f ? node.biome : other.biome;
                        }
                    }
                }

                if (bestInfluence > 1.0f || bestBiome == BiomeType.None)
                {
                    biomes[x, y] = BiomeType.None;
                    continue;
                }

                if (s.holeChance > 0f && nodes.Count > 0)
                {
                    float distFromCenter = Vector2.Distance(new Vector2(x, y), nodes[0].position);
                    if (distFromCenter > nodes[0].radius * 1.2f)
                    {
                        float hNoise = Mathf.PerlinNoise(
                            x * s.holeNoiseScale + s.noiseOffset.x + 511f,
                            y * s.holeNoiseScale + s.noiseOffset.y + 701f
                        );
                        if (hNoise > s.holeThreshold - (s.holeChance * 0.35f))
                        {
                            biomes[x, y] = BiomeType.None;
                            continue;
                        }
                    }
                }

                biomes[x, y] = bestBiome;
                flags[x, y] |= CellFlag.Walkable;
            }
        }
    }

    private static void ComputeBoundaryFlagsPure(int width, int height, BiomeType[,] biomes, CellFlag[,] flags)
    {
        int[] dx = { 1, -1, 0, 0 };
        int[] dy = { 0, 0, 1, -1 };

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                BiomeType current = biomes[x, y];
                if (current == BiomeType.None) continue;

                for (int d = 0; d < 4; d++)
                {
                    int nx = x + dx[d];
                    int ny = y + dy[d];

                    if (nx < 0 || nx >= width || ny < 0 || ny >= height)
                    {
                        flags[x, y] |= CellFlag.ShoreEdge;
                        continue;
                    }

                    BiomeType neighbor = biomes[nx, ny];
                    if (neighbor == BiomeType.None)
                    {
                        flags[x, y] |= CellFlag.ShoreEdge;
                    }
                    else if (neighbor != current)
                    {
                        flags[x, y] |= CellFlag.BiomeBorder;
                    }
                }
            }
        }
    }

    private static void PlaceSetPiecesPure(
        int width,
        int height,
        List<MapNode> nodes,
        CellFlag[,] flags,
        out List<Vector2Int> cells,
        out List<string> ids)
    {
        cells = new List<Vector2Int>();
        ids = new List<string>();
        if (nodes.Count == 0) return;

        AddSetPieceCell(width, height, flags, cells, ids, "StartHub", nodes[0].position);

        for (int i = 1; i < nodes.Count; i++)
        {
            if (nodes[i].connectedNodeIds.Count == 1 || i % 4 == 0)
            {
                AddSetPieceCell(width, height, flags, cells, ids, "Landmark_" + i, nodes[i].position);
            }
        }
    }

    private static void AddSetPieceCell(
        int width,
        int height,
        CellFlag[,] flags,
        List<Vector2Int> cells,
        List<string> ids,
        string id,
        Vector2 desiredPos)
    {
        Vector2Int bestCell = FindNearestWalkableCellPure(
            width,
            height,
            flags,
            Mathf.Clamp(Mathf.RoundToInt(desiredPos.x), 0, width - 1),
            Mathf.Clamp(Mathf.RoundToInt(desiredPos.y), 0, height - 1)
        );

        flags[bestCell.x, bestCell.y] |= CellFlag.SetPiece;
        cells.Add(bestCell);
        ids.Add(id);
    }

    private static Vector2Int FindNearestWalkableCellPure(int width, int height, CellFlag[,] flags, int startX, int startY)
    {
        if ((flags[startX, startY] & CellFlag.Walkable) != 0)
            return new Vector2Int(startX, startY);

        int maxR = Mathf.Max(width, height);
        for (int r = 1; r < maxR; r++)
        {
            for (int oy = -r; oy <= r; oy++)
            {
                for (int ox = -r; ox <= r; ox++)
                {
                    int nx = startX + ox;
                    int ny = startY + oy;
                    if (nx < 0 || nx >= width || ny < 0 || ny >= height) continue;
                    if ((flags[nx, ny] & CellFlag.Walkable) != 0)
                        return new Vector2Int(nx, ny);
                }
            }
        }
        return new Vector2Int(startX, startY);
    }

    private void UpdatePreviewTexture()
    {
        if (_previewTexture == null || _previewTexture.width != width || _previewTexture.height != height)
        {
            _previewTexture = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };
        }

        Color[] pixels = new Color[width * height];
        Color voidColor = new Color(0.06f, 0.05f, 0.04f, 1f);

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                BiomeType b = _biomes[x, y];
                CellFlag f = _flags[x, y];

                if (b == BiomeType.None)
                {
                    pixels[y * width + x] = voidColor;
                    continue;
                }

                BiomeProfile profile = GetBiomeProfile(b);
                Color col = profile.baseColor;

                if ((f & CellFlag.ShoreEdge) != 0)
                    col = Color.Lerp(col, profile.edgeColor, 0.75f);
                else if ((f & CellFlag.BiomeBorder) != 0)
                    col = Color.Lerp(col, Color.black, 0.25f);

                if ((f & CellFlag.SetPiece) != 0)
                    col = Color.yellow;

                pixels[y * width + x] = col;
            }
        }

        _previewTexture.SetPixels(pixels);
        _previewTexture.Apply();

        if (previewQuadRenderer != null)
        {
            previewQuadRenderer.sharedMaterial.mainTexture = _previewTexture;
        }
    }

    private void ApplyToTilemap()
    {
        if (groundTilemap == null || groundRuleTile == null) return;

        groundTilemap.ClearAllTiles();

        int bw = Mathf.Max(1, blockWidth);
        int bh = Mathf.Max(1, blockHeight);

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                if ((_flags[x, y] & CellFlag.Walkable) == 0) continue;

                bool isShore = (_flags[x, y] & CellFlag.ShoreEdge) != 0;
                TileBase tileToPaint = (isShore && shoreRuleTile != null) ? shoreRuleTile : groundRuleTile;

                Vector3Int basePos = GridToTileBasePos(x, y, bw, bh);

                for (int dy = 0; dy < bh; dy++)
                {
                    for (int dx = 0; dx < bw; dx++)
                    {
                        Vector3Int pos = new Vector3Int(basePos.x + dx, basePos.y + dy, basePos.z);
                        groundTilemap.SetTile(pos, tileToPaint);
                    }
                }
            }
        }

        groundTilemap.RefreshAllTiles();
    }

    public Vector3Int GridToTileBasePos(int x, int y, int bw = -1, int bh = -1)
    {
        if (bw <= 0) bw = Mathf.Max(1, blockWidth);
        if (bh <= 0) bh = Mathf.Max(1, blockHeight);

        int tileX = (x - width / 2) * bw;
        int tileY = (y - height / 2) * bh;
        return new Vector3Int(tileX, tileY, 0);
    }

    public Vector3 GridToWorld(int x, int y)
    {
        int bw = Mathf.Max(1, blockWidth);
        int bh = Mathf.Max(1, blockHeight);
        Vector3Int basePos = GridToTileBasePos(x, y, bw, bh);

        float localX = (basePos.x + bw * 0.5f) * cellSize;
        float localY = (basePos.y + bh * 0.5f) * cellSize;
        return transform.position + new Vector3(localX, localY, 0f);
    }

    private BiomeProfile GetBiomeProfile(BiomeType type)
    {
        for (int i = 0; i < biomeProfiles.Count; i++)
        {
            if (biomeProfiles[i].biomeType == type)
                return biomeProfiles[i];
        }
        return biomeProfiles[0];
    }

    private static BiomeProfileData PickNeighborBiomePure(List<BiomeProfileData> profiles, System.Random rng, BiomeType current)
    {
        if (profiles.Count <= 1 || rng.NextDouble() < 0.35f)
        {
            for (int i = 0; i < profiles.Count; i++)
                if (profiles[i].biomeType == current) return profiles[i];
            return profiles[0];
        }

        int currentIdx = 0;
        for (int i = 0; i < profiles.Count; i++)
        {
            if (profiles[i].biomeType == current)
            {
                currentIdx = i;
                break;
            }
        }

        int nextIdx = rng.Next(profiles.Count);
        if (nextIdx == currentIdx)
            nextIdx = (currentIdx + 1) % profiles.Count;

        return profiles[nextIdx];
    }

    private static void ConnectNodes(MapNode a, MapNode b)
    {
        if (!a.connectedNodeIds.Contains(b.id)) a.connectedNodeIds.Add(b.id);
        if (!b.connectedNodeIds.Contains(a.id)) b.connectedNodeIds.Add(a.id);
    }

    private static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a;
        float lenSq = ab.sqrMagnitude;
        if (lenSq < 0.0001f) return Vector2.Distance(p, a);
        float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / lenSq);
        return Vector2.Distance(p, a + ab * t);
    }

    private void OnDrawGizmosSelected()
    {
        if (_nodes == null || _nodes.Count == 0) return;

        Gizmos.color = Color.cyan;
        for (int i = 0; i < _nodes.Count; i++)
        {
            Vector3 p = GridToWorld(Mathf.RoundToInt(_nodes[i].position.x), Mathf.RoundToInt(_nodes[i].position.y));
            Gizmos.DrawWireSphere(p, _nodes[i].radius * 0.35f * cellSize);

            for (int c = 0; c < _nodes[i].connectedNodeIds.Count; c++)
            {
                int targetId = _nodes[i].connectedNodeIds[c];
                if (targetId <= _nodes[i].id) continue;
                Vector3 q = GridToWorld(Mathf.RoundToInt(_nodes[targetId].position.x), Mathf.RoundToInt(_nodes[targetId].position.y));
                Gizmos.DrawLine(p, q);
            }
        }
    }
}