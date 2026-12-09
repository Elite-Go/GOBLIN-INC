using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

[CreateAssetMenu(fileName = "SharedGroupRuleTile", menuName = "2D/Tiles/Shared Group Rule Tile")]
public class SharedGroupRuleTile : RuleTile
{
    [Header("같은 타일로 취급할 타일 목록 (Ground, Grass 등)")]
    public List<TileBase> sharedTiles = new List<TileBase>();

    [Header("동적 생성/삭제 시 애니메이션 프레임 동기화")]
    public bool syncAnimationTime = true;

    public override bool RuleMatch(int neighbor, TileBase other)
    {
        if (other == null)
        {
            return base.RuleMatch(neighbor, other);
        }

        bool isSameGroup = IsInSharedGroup(other);

        if (neighbor == TilingRule.Neighbor.This)
        {
            return isSameGroup;
        }

        if (neighbor == TilingRule.Neighbor.NotThis)
        {
            return !isSameGroup;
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

    private bool IsInSharedGroup(TileBase candidate)
    {
        if (candidate == null) return false;
        if (candidate == this) return true;

        TileBase resolvedCandidate = UnwrapOverride(candidate);
        if (resolvedCandidate == this) return true;

        if (sharedTiles != null)
        {
            for (int i = 0; i < sharedTiles.Count; i++)
            {
                TileBase entry = sharedTiles[i];
                if (entry == null) continue;
                if (entry == candidate || entry == resolvedCandidate) return true;

                TileBase resolvedEntry = UnwrapOverride(entry);
                if (resolvedEntry == candidate || resolvedEntry == resolvedCandidate) return true;
            }
        }

        return false;
    }

    private static TileBase UnwrapOverride(TileBase tile)
    {
        RuleOverrideTile overrideTile = tile as RuleOverrideTile;
        if (overrideTile == null) return tile;

        if (overrideTile.m_InstanceTile != null) return overrideTile.m_InstanceTile;
        if (overrideTile.m_Tile != null) return overrideTile.m_Tile;
        return tile;
    }
}