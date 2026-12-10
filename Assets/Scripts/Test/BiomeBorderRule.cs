using System;
using UnityEngine;
using UnityEngine.Tilemaps;

[Serializable]
public enum BorderDirection
{
    Any = 0,
    Up,
    Down,
    Left,
    Right
}

[Serializable]
public class BiomeBorderRule
{
    public string ruleName;
    public BiomeType fromBiome; // 현재 셀 바이옴 (예: Grass)
    public BiomeType toBiome;   // 맞닿은 인접 셀 바이옴 (예: Ground)
    public BorderDirection direction = BorderDirection.Any;

    [Tooltip("해당 경계에 배치할 타일 (단일 Tile 또는 방향 대응 RuleTile)")]
    public TileBase borderTile;
}