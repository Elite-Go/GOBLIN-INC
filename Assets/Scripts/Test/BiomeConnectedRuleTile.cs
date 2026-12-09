using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

[CreateAssetMenu(fileName = "BiomeConnectedRuleTile", menuName = "2D/Tiles/Biome Connected Rule Tile")]
public class BiomeConnectedRuleTile : RuleTile
{
    [Header("같은 타일로 취급할 원본/오버라이드 룰 타일 목록")]
    public List<TileBase> connectedTiles = new List<TileBase>();

    [Header("애니메이션 프레임 동기화 여부")]
    public bool syncAnimationTime = true;

    public override bool RuleMatch(int neighbor, TileBase other)
    {
        TileBase resolvedOther = ResolveTile(other);
        TileBase resolvedSelf = ResolveTile(this);

        if (neighbor == TilingRule.Neighbor.This)
        {
            return IsSameGroup(resolvedSelf, resolvedOther);
        }

        if (neighbor == TilingRule.Neighbor.NotThis)
        {
            return !IsSameGroup(resolvedSelf, resolvedOther);
        }

        return base.RuleMatch(neighbor, other);
    }

    public override bool GetTileAnimationData(Vector3Int position, ITilemap tilemap, ref TileAnimationData tileAnimationData)
    {
        bool hasAnim = base.GetTileAnimationData(position, tilemap, ref tileAnimationData);
        if (hasAnim && syncAnimationTime)
        {
            tileAnimationData.animationStartTime = 0f;
        }
        return hasAnim;
    }

    private static TileBase ResolveTile(TileBase tile)
    {
        if (tile is RuleOverrideTile overrideTile && overrideTile.m_InstanceTile != null)
        {
            return overrideTile.m_InstanceTile;
        }
        return tile;
    }

    private bool IsSameGroup(TileBase selfTile, TileBase otherTile)
    {
        if (otherTile == null) return false;
        if (otherTile == selfTile || otherTile == this) return true;

        if (connectedTiles != null)
        {
            for (int i = 0; i < connectedTiles.Count; i++)
            {
                TileBase candidate = ResolveTile(connectedTiles[i]);
                if (candidate == otherTile)
                {
                    return true;
                }
            }
        }

        return false;
    }
}