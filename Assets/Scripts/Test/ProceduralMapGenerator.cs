using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;
using NavMeshPlus.Components;
using UnityEngine.UI;

public class ProceduralMapGenerator : MonoBehaviour
{
    [Header("Grid & Seed")]
    [Min(24)] public int width = 100;
    [Min(24)] public int height = 70;
    public float cellSize = 1f;
    public int seed = 20261207;
    public bool randomizeSeedOnGenerate = false;
    public bool generateOnStart = true;

    [Header("2x3 Tile Block Rule")]
    [Min(1)] public int blockWidth = 2;
    [Min(1)] public int blockHeight = 3;
    [Range(0.4f, 1.5f)] public float visualVerticalScale = 0.72f;

    [Header("Graph Layout")]
    [Min(3)] public int nodeCount = 12;
    public float minNodeDistance = 16f;
    public float maxNodeDistance = 28f;
    [Range(0f, 0.5f)] public float extraLoopChance = 0.2f;

    [Header("Organic Shaping")]
    [Min(4)] public int edgeSafeMargin = 16;
    public float warpNoiseScale = 0.045f;
    public float warpStrength = 10f;
    [Tooltip("0으로 두면 추가 노이즈 연산을 생략해 속도를 높입니다.")]
    public float detailNoiseScale = 0.14f;
    public float detailNoiseStrength = 0f;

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
    
    [Header("Biome Border Overlay")]
    public Tilemap borderTilemap;
    public List<BiomeBorderRule> biomeBorderRules = new List<BiomeBorderRule>();

    [Header("Tilemap & Navigation Surface")]
    public Tilemap groundTilemap;
    public TileBase groundRuleTile;
    public TileBase shoreRuleTile;
    public RawImage previewRawImage;
    public NavMeshSurface navigationSurface;
    public bool bakeNavigationSurfaceOnComplete = true;

    public event Action OnMapGenerationCompleted;

    private BiomeType[,] _biomes;
    private CellFlag[,] _flags;
    private readonly List<MapNode> _nodes = new List<MapNode>();
    private readonly List<SetPieceSpawn> _setPieces = new List<SetPieceSpawn>();
    private Texture2D _previewTexture;

    public IReadOnlyList<MapNode> Nodes => _nodes;
    public IReadOnlyList<SetPieceSpawn> SetPieces => _setPieces;

    private void Start()
    {
        if (generateOnStart)
        {
            GenerateMap();
        }
    }

    [ContextMenu("Generate Map")]
    public void GenerateMap()
    {
        if (randomizeSeedOnGenerate)
            seed = Environment.TickCount;

        var rng = new System.Random(seed);
        Vector2 noiseOffset = new Vector2(
            (float)(rng.NextDouble() * 10000.0),
            (float)(rng.NextDouble() * 10000.0)
        );

        _biomes = new BiomeType[width, height];
        _flags = new CellFlag[width, height];
        _nodes.Clear();
        _setPieces.Clear();

        BuildNodeGraph(rng);
        RasterizeBiomesAndHoles(noiseOffset);
        ComputeBoundaryFlags();
        PlaceSetPieces();

        UpdatePreviewTexture();
        ApplyToTilemapBlock();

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

    [ContextMenu("Bake Navigation Surface")]
    public void BakeNavigationSurface()
    {
        if (navigationSurface == null)
        {
            navigationSurface = GetComponent<NavMeshSurface>();
        }

        if (navigationSurface == null) return;

        Physics2D.SyncTransforms();
        navigationSurface.BuildNavMesh();
    }

    private void BuildNodeGraph(System.Random rng)
    {
        Vector2 center = new Vector2(width * 0.5f, height * 0.5f);
        BiomeType startBiome = GetRandomBiome(rng);
        _nodes.Add(new MapNode(0, center, 15f, startBiome, isHub: true));

        float safeMargin = Mathf.Max(edgeSafeMargin, warpStrength + detailNoiseStrength + 8f);

        int guard = 0;
        while (_nodes.Count < nodeCount && guard < nodeCount * 50)
        {
            guard++;
            MapNode parent = _nodes[rng.Next(_nodes.Count)];
            float angle = (float)(rng.NextDouble() * Math.PI * 2.0);
            float dist = minNodeDistance + (float)(rng.NextDouble() * (maxNodeDistance - minNodeDistance));

            Vector2 candidatePos = parent.position + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * dist;

            if (candidatePos.x < safeMargin || candidatePos.x > width - safeMargin ||
                candidatePos.y < safeMargin || candidatePos.y > height - safeMargin)
                continue;

            bool tooClose = false;
            for (int i = 0; i < _nodes.Count; i++)
            {
                if (Vector2.Distance(_nodes[i].position, candidatePos) < minNodeDistance * 0.72f)
                {
                    tooClose = true;
                    break;
                }
            }
            if (tooClose) continue;

            BiomeType nextBiome = PickNeighborBiome(rng, parent.biome);
            float radius = dist * 0.68f * GetBiomeProfile(nextBiome).radiusScale;

            float maxAllowedX = Mathf.Min(candidatePos.x - safeMargin * 0.5f, (width - safeMargin * 0.5f) - candidatePos.x);
            float maxAllowedY = Mathf.Min(candidatePos.y - safeMargin * 0.5f, (height - safeMargin * 0.5f) - candidatePos.y);
            float maxAllowedRadius = Mathf.Max(6f, Mathf.Min(maxAllowedX, maxAllowedY));
            radius = Mathf.Min(radius, maxAllowedRadius);

            var newNode = new MapNode(_nodes.Count, candidatePos, radius, nextBiome);
            ConnectNodes(parent, newNode);
            _nodes.Add(newNode);
        }

        for (int i = 0; i < _nodes.Count; i++)
        {
            for (int j = i + 2; j < _nodes.Count; j++)
            {
                if (rng.NextDouble() > extraLoopChance) continue;
                float d = Vector2.Distance(_nodes[i].position, _nodes[j].position);
                if (d <= maxNodeDistance * 1.15f)
                {
                    ConnectNodes(_nodes[i], _nodes[j]);
                }
            }
        }
    }

    private void RasterizeBiomesAndHoles(Vector2 noiseOffset)
    {
        float bwWorld = Mathf.Max(1, blockWidth) * cellSize;
        float bhWorld = Mathf.Max(1, blockHeight) * cellSize * visualVerticalScale;
        float aspectRatioY = bhWorld / Mathf.Max(0.0001f, bwWorld);
        bool useDetailNoise = detailNoiseStrength > 0.0001f;

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                if (x == 0 || x == width - 1 || y == 0 || y == height - 1)
                {
                    _biomes[x, y] = BiomeType.None;
                    continue;
                }

                float wx = (Mathf.PerlinNoise(x * warpNoiseScale + noiseOffset.x, y * warpNoiseScale + noiseOffset.y) - 0.5f) * 2f * warpStrength;
                float wy = (Mathf.PerlinNoise(x * warpNoiseScale + noiseOffset.x + 137f, y * warpNoiseScale + noiseOffset.y + 293f) - 0.5f) * 2f * warpStrength;

                if (useDetailNoise)
                {
                    wx += (Mathf.PerlinNoise(x * detailNoiseScale + noiseOffset.x + 91f, y * detailNoiseScale + noiseOffset.y + 47f) - 0.5f) * 2f * detailNoiseStrength;
                    wy += (Mathf.PerlinNoise(x * detailNoiseScale + noiseOffset.x + 211f, y * detailNoiseScale + noiseOffset.y + 389f) - 0.5f) * 2f * detailNoiseStrength;
                }

                Vector2 warpedPos = new Vector2(x + wx, (y + wy) * aspectRatioY);

                BiomeType bestBiome = BiomeType.None;
                float bestInfluence = float.MaxValue;

                for (int i = 0; i < _nodes.Count; i++)
                {
                    MapNode node = _nodes[i];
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

                        MapNode other = _nodes[targetId];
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
                    _biomes[x, y] = BiomeType.None;
                    continue;
                }

                if (holeChance > 0f && _nodes.Count > 0)
                {
                    float distFromCenter = Vector2.Distance(new Vector2(x, y), _nodes[0].position);
                    if (distFromCenter > _nodes[0].radius * 1.2f)
                    {
                        float hNoise = Mathf.PerlinNoise(
                            x * holeNoiseScale + noiseOffset.x + 511f,
                            y * holeNoiseScale + noiseOffset.y + 701f
                        );
                        if (hNoise > holeThreshold - (holeChance * 0.35f))
                        {
                            _biomes[x, y] = BiomeType.None;
                            continue;
                        }
                    }
                }

                _biomes[x, y] = bestBiome;
                _flags[x, y] |= CellFlag.Walkable;
            }
        }
    }

    private void ComputeBoundaryFlags()
    {
        int[] dx = { 1, -1, 0, 0 };
        int[] dy = { 0, 0, 1, -1 };

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                BiomeType current = _biomes[x, y];
                if (current == BiomeType.None) continue;

                for (int d = 0; d < 4; d++)
                {
                    int nx = x + dx[d];
                    int ny = y + dy[d];

                    if (nx < 0 || nx >= width || ny < 0 || ny >= height)
                    {
                        _flags[x, y] |= CellFlag.ShoreEdge;
                        continue;
                    }

                    BiomeType neighbor = _biomes[nx, ny];
                    if (neighbor == BiomeType.None)
                    {
                        _flags[x, y] |= CellFlag.ShoreEdge;
                    }
                    else if (neighbor != current)
                    {
                        _flags[x, y] |= CellFlag.BiomeBorder;
                    }
                }
            }
        }
    }

    private void PlaceSetPieces()
    {
        if (_nodes.Count == 0) return;

        RegisterSetPiece("StartHub", _nodes[0].position);

        for (int i = 1; i < _nodes.Count; i++)
        {
            if (_nodes[i].connectedNodeIds.Count == 1 || i % 4 == 0)
            {
                RegisterSetPiece("Landmark_" + i, _nodes[i].position);
            }
        }
    }

    private void RegisterSetPiece(string id, Vector2 desiredPos)
    {
        Vector2Int bestCell = FindNearestWalkableCell(
            Mathf.Clamp(Mathf.RoundToInt(desiredPos.x), 0, width - 1),
            Mathf.Clamp(Mathf.RoundToInt(desiredPos.y), 0, height - 1)
        );

        _flags[bestCell.x, bestCell.y] |= CellFlag.SetPiece;
        _setPieces.Add(new SetPieceSpawn
        {
            id = id,
            gridPos = bestCell,
            worldPos = GridToWorld(bestCell.x, bestCell.y)
        });
    }

    private Vector2Int FindNearestWalkableCell(int startX, int startY)
    {
        if ((_flags[startX, startY] & CellFlag.Walkable) != 0)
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
                    if ((_flags[nx, ny] & CellFlag.Walkable) != 0)
                        return new Vector2Int(nx, ny);
                }
            }
        }
        return new Vector2Int(startX, startY);
    }

    private void UpdatePreviewTexture()
    {
        if (previewRawImage == null) return;

        if (_previewTexture == null || _previewTexture.width != width || _previewTexture.height != height)
        {
            if (_previewTexture != null)
            {
                Destroy(_previewTexture);
            }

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

        previewRawImage.texture = _previewTexture;
    }
    private TileBase ResolveTileForCell(int x, int y, bool isShore)
    {
        BiomeType biome = (_biomes != null && x >= 0 && x < width && y >= 0 && y < height)
            ? _biomes[x, y]
            : BiomeType.None;

        BiomeProfile profile = biome != BiomeType.None ? GetBiomeProfile(biome) : null;

        if (isShore)
        {
            if (profile != null && profile.shoreRuleTile != null)
                return profile.shoreRuleTile;
            if (shoreRuleTile != null)
                return shoreRuleTile;
        }

        if (profile != null && profile.ruleTile != null)
            return profile.ruleTile;

        return groundRuleTile;
    }
    
    private TileBase ResolveDirectionalBorderTile(BiomeType current, BiomeType neighbor, BorderDirection dir)
    {
        if (current == BiomeType.None || neighbor == BiomeType.None || current == neighbor)
            return null;

        // 1순위: 정확한 방향 일치 규칙
        for (int i = 0; i < biomeBorderRules.Count; i++)
        {
            BiomeBorderRule rule = biomeBorderRules[i];
            if (rule == null || rule.borderTile == null) continue;

            if (rule.fromBiome == current && rule.toBiome == neighbor && rule.direction == dir)
                return rule.borderTile;
        }

        // 2순위: Any 방향 규칙
        for (int i = 0; i < biomeBorderRules.Count; i++)
        {
            BiomeBorderRule rule = biomeBorderRules[i];
            if (rule == null || rule.borderTile == null) continue;

            if (rule.fromBiome == current && rule.toBiome == neighbor && rule.direction == BorderDirection.Any)
                return rule.borderTile;
        }

        return null;
    }
    
    
    private void ApplyToTilemapBlock()
    {
        if (groundTilemap == null) return;

        groundTilemap.ClearAllTiles();

        int bw = Mathf.Max(1, blockWidth);
        int bh = Mathf.Max(1, blockHeight);

        int minTileX = (0 - width / 2) * bw;
        int minTileY = (0 - height / 2) * bh;
        int totalTileW = width * bw;
        int totalTileH = height * bh;

        TileBase[] blockTiles = new TileBase[totalTileW * totalTileH];

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                if ((_flags[x, y] & CellFlag.Walkable) == 0) continue;

                bool isShore = (_flags[x, y] & CellFlag.ShoreEdge) != 0;
                TileBase tileToPaint = ResolveTileForCell(x, y, isShore);
                if (tileToPaint == null) continue;

                int baseX = (x - width / 2) * bw - minTileX;
                int baseY = (y - height / 2) * bh - minTileY;

                for (int dy = 0; dy < bh; dy++)
                {
                    int rowIndex = (baseY + dy) * totalTileW;
                    for (int dx = 0; dx < bw; dx++)
                    {
                        blockTiles[rowIndex + baseX + dx] = tileToPaint;
                    }
                }
            }
        }

        BoundsInt bounds = new BoundsInt(minTileX, minTileY, 0, totalTileW, totalTileH, 1);
        groundTilemap.SetTilesBlock(bounds, blockTiles);
        groundTilemap.RefreshAllTiles();

        ApplyBorderToTilemapBlock(minTileX, minTileY, totalTileW, totalTileH, bw, bh);
    }

    private void ApplyBorderToTilemapBlock(int minTileX, int minTileY, int totalTileW, int totalTileH, int bw, int bh)
    {
        if (borderTilemap == null) return;

        borderTilemap.ClearAllTiles();

        if (biomeBorderRules == null || biomeBorderRules.Count == 0)
        {
            borderTilemap.RefreshAllTiles();
            return;
        }

        TileBase[] borderTiles = new TileBase[totalTileW * totalTileH];

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                if ((_flags[x, y] & CellFlag.Walkable) == 0) continue;
                if ((_flags[x, y] & CellFlag.BiomeBorder) == 0) continue;

                BiomeType currentBiome = _biomes[x, y];
                if (currentBiome == BiomeType.None) continue;

                int baseX = (x - width / 2) * bw - minTileX;
                int baseY = (y - height / 2) * bh - minTileY;

                // 위쪽 이웃 (y + 1) -> 2x3 블록의 최상단 행 (dy = bh - 1)
                if (y + 1 < height && (_flags[x, y + 1] & CellFlag.Walkable) != 0)
                {
                    TileBase upTile = ResolveDirectionalBorderTile(currentBiome, _biomes[x, y + 1], BorderDirection.Up);
                    if (upTile != null)
                    {
                        int rowIndex = (baseY + bh - 1) * totalTileW;
                        for (int dx = 0; dx < bw; dx++)
                        {
                            borderTiles[rowIndex + baseX + dx] = upTile;
                        }
                    }
                }

                // 아래쪽 이웃 (y - 1) -> 2x3 블록의 최하단 행 (dy = 0)
                if (y - 1 >= 0 && (_flags[x, y - 1] & CellFlag.Walkable) != 0)
                {
                    TileBase downTile =
                        ResolveDirectionalBorderTile(currentBiome, _biomes[x, y - 1], BorderDirection.Down);
                    if (downTile != null)
                    {
                        int rowIndex = baseY * totalTileW;
                        for (int dx = 0; dx < bw; dx++)
                        {
                            borderTiles[rowIndex + baseX + dx] = downTile;
                        }
                    }
                }

                // 왼쪽 이웃 (x - 1) -> 2x3 블록의 최좌측 열 (dx = 0)
                if (x - 1 >= 0 && (_flags[x - 1, y] & CellFlag.Walkable) != 0)
                {
                    TileBase leftTile =
                        ResolveDirectionalBorderTile(currentBiome, _biomes[x - 1, y], BorderDirection.Left);
                    if (leftTile != null)
                    {
                        for (int dy = 0; dy < bh; dy++)
                        {
                            borderTiles[(baseY + dy) * totalTileW + baseX] = leftTile;
                        }
                    }
                }

                // 오른쪽 이웃 (x + 1) -> 2x3 블록의 최우측 열 (dx = bw - 1)
                if (x + 1 < width && (_flags[x + 1, y] & CellFlag.Walkable) != 0)
                {
                    TileBase rightTile =
                        ResolveDirectionalBorderTile(currentBiome, _biomes[x + 1, y], BorderDirection.Right);
                    if (rightTile != null)
                    {
                        for (int dy = 0; dy < bh; dy++)
                        {
                            borderTiles[(baseY + dy) * totalTileW + baseX + bw - 1] = rightTile;
                        }
                    }
                }
            }
        }

        BoundsInt bounds = new BoundsInt(minTileX, minTileY, 0, totalTileW, totalTileH, 1);
        borderTilemap.SetTilesBlock(bounds, borderTiles);
        borderTilemap.RefreshAllTiles();
    }

    public void SetWalkableBlock(int gridX, int gridY, bool walkable, BiomeType biome = BiomeType.Grassland)
    {
        if (groundTilemap == null) return;
        if (gridX < 0 || gridX >= width || gridY < 0 || gridY >= height) return;
    
        if (walkable)
        {
            _biomes[gridX, gridY] = biome;
            _flags[gridX, gridY] |= CellFlag.Walkable;
        }
        else
        {
            _biomes[gridX, gridY] = BiomeType.None;
            _flags[gridX, gridY] &= ~CellFlag.Walkable;
        }
    
        int bw = Mathf.Max(1, blockWidth);
        int bh = Mathf.Max(1, blockHeight);
        Vector3Int basePos = GridToTileBasePos(gridX, gridY, bw, bh);
    
        bool isShore = (_flags[gridX, gridY] & CellFlag.ShoreEdge) != 0;
        TileBase tileToPaint = walkable ? ResolveTileForCell(gridX, gridY, isShore) : null;
    
        for (int dy = 0; dy < bh; dy++)
        {
            for (int dx = 0; dx < bw; dx++)
            {
                Vector3Int pos = new Vector3Int(basePos.x + dx, basePos.y + dy, basePos.z);
                groundTilemap.SetTile(pos, tileToPaint);
            }
        }
    
        BoundsInt dirtyBounds = new BoundsInt(
            basePos.x - 1,
            basePos.y - 1,
            basePos.z,
            bw + 2,
            bh + 2,
            1
        );
    
        foreach (Vector3Int pos in dirtyBounds.allPositionsWithin)
        {
            groundTilemap.RefreshTile(pos);
        }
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

    private BiomeType GetRandomBiome(System.Random rng)
    {
        return biomeProfiles[rng.Next(biomeProfiles.Count)].biomeType;
    }

    private BiomeType PickNeighborBiome(System.Random rng, BiomeType current)
    {
        if (biomeProfiles.Count <= 1 || rng.NextDouble() < 0.35f)
            return current;

        BiomeType next = GetRandomBiome(rng);
        return next == current ? biomeProfiles[(biomeProfiles.FindIndex(p => p.biomeType == current) + 1) % biomeProfiles.Count].biomeType : next;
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