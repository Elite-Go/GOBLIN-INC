using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

public enum BiomeType
{
    None = 0,       // 공허 / 바다
    Grassland,      // 초원 / 사바나 (밝은 톤)
    ForestSwamp,    // 삼림 / 늪지 (어두운 톤)
    RockyWasteland  // 황무지 / 암석
}

public enum CellFlag : byte
{
    None        = 0,
    Walkable    = 1 << 0,
    ShoreEdge   = 1 << 1, // 대륙 외곽(바다/공허) 접경
    BiomeBorder = 1 << 2, // 다른 바이옴과 맞닿는 경계
    SetPiece    = 1 << 3  // 시작점 / 랜드마크 / 특수 구조물 자리
}

[System.Serializable]
public class BiomeProfile
{
    public BiomeType biomeType;
    public Color baseColor = Color.green;
    public Color edgeColor = new Color(0.15f, 0.25f, 0.12f);
    [Range(0.1f, 3f)] public float radiusScale = 1f;
    [Range(0f, 0.5f)] public float holeChance = 0.08f;

    [Header("Biome Tilemap Assets")]
    public TileBase ruleTile;
    public TileBase shoreRuleTile;
}

public class MapNode
{
    public int id;
    public Vector2 position;
    public float radius;
    public BiomeType biome;
    public bool isHub;
    public readonly List<int> connectedNodeIds = new List<int>();

    public MapNode(int id, Vector2 position, float radius, BiomeType biome, bool isHub = false)
    {
        this.id = id;
        this.position = position;
        this.radius = radius;
        this.biome = biome;
        this.isHub = isHub;
    }
}

public struct SetPieceSpawn
{
    public string id;
    public Vector2Int gridPos;
    public Vector2 worldPos;
}