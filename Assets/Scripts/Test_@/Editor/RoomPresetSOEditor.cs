#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace DungeonSystem.Editor
{
    [CustomEditor(typeof(RoomPresetSO))]
    public class RoomPresetSOEditor : UnityEditor.Editor
    {
        private RoomPresetSO _preset;
        private readonly Dictionary<TileBase, Texture2D> _spriteIconCache = new Dictionary<TileBase, Texture2D>();

        // 프리뷰 영역 높이
        private const float PreviewHeight = 280f;

        private void OnEnable()
        {
            _preset = (RoomPresetSO)target;
        }

        private void OnDisable()
        {
            _spriteIconCache.Clear();
        }

        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();

            if (_preset == null) return;

            EditorGUILayout.Space(10);
            DrawSummaryHeader();

            EditorGUILayout.Space(4);
            DrawMiniMapPreview();
        }

        private void DrawSummaryHeader()
        {
            EditorGUILayout.BeginVertical("box");
            EditorGUILayout.LabelField("🗺️ 방 프리셋 미니맵 프리뷰", EditorStyles.boldLabel);

            string doorSummary = _preset.availableDoors == DoorDirection.None
                ? "없음"
                : _preset.availableDoors.ToString();

            EditorGUILayout.LabelField(
                $"타입: {_preset.roomType}  |  크기: {_preset.roomSize.x} x {_preset.roomSize.y}  |  출입구: {doorSummary}",
                EditorStyles.miniLabel);
            EditorGUILayout.LabelField(
                $"바닥 타일: {_preset.floorTiles.Count}개  |  장식 타일: {_preset.decoTiles.Count}개  |  스폰: {_preset.spawnPoints.Count}개",
                EditorStyles.miniLabel);
            EditorGUILayout.EndVertical();
        }

        private void DrawMiniMapPreview()
        {
            Rect outerRect = GUILayoutUtility.GetRect(10f, PreviewHeight, GUILayout.ExpandWidth(true));
            if (outerRect.width <= 1f || outerRect.height <= 1f) return;

            // 배경 프레임
            EditorGUI.DrawRect(outerRect, new Color(0.13f, 0.14f, 0.16f, 1f));
            DrawRectBorder(outerRect, new Color(0.28f, 0.30f, 0.34f, 1f), 1f);

            // 전체 타일/마커 좌표 바운딩 계산
            if (!TryComputeBounds(out int minX, out int maxX, out int minY, out int maxY))
            {
                GUI.Label(outerRect, "표시할 타일이나 마커 데이터가 없습니다.", CreateCenteredLabelStyle());
                return;
            }

            int spanX = Mathf.Max(1, maxX - minX + 1);
            int spanY = Mathf.Max(1, maxY - minY + 1);

            const float padding = 16f;
            float availW = Mathf.Max(10f, outerRect.width - padding * 2f);
            float availH = Mathf.Max(10f, outerRect.height - padding * 2f);

            // 정사각형 셀 비율 유지
            float cellSize = Mathf.Clamp(Mathf.Min(availW / spanX, availH / spanY), 2f, 28f);
            float gridW = spanX * cellSize;
            float gridH = spanY * cellSize;

            float originX = outerRect.x + (outerRect.width - gridW) * 0.5f;
            // GUI Y축은 위에서 아래로 증가하므로 타일 Y는 반전
            float originY = outerRect.y + (outerRect.height + gridH) * 0.5f;

            // 1. 바닥 타일 렌더링
            foreach (var tileData in _preset.floorTiles)
            {
                Rect cellRect = CellToGuiRect(tileData.position.x, tileData.position.y, minX, minY, originX, originY, cellSize);
                Texture2D icon = GetTilePreviewTexture(tileData.tile);

                if (icon != null)
                {
                    GUI.DrawTexture(cellRect, icon, ScaleMode.StretchToFill, true);
                }
                else
                {
                    EditorGUI.DrawRect(cellRect, new Color(0.45f, 0.52f, 0.62f, 1f));
                }
            }

            // 2. 장식 타일 렌더링
            foreach (var decoData in _preset.decoTiles)
            {
                Rect cellRect = CellToGuiRect(decoData.position.x, decoData.position.y, minX, minY, originX, originY, cellSize);
                Texture2D icon = GetTilePreviewTexture(decoData.tile);

                if (icon != null)
                {
                    GUI.DrawTexture(cellRect, icon, ScaleMode.StretchToFill, true);
                }
                else
                {
                    Rect inner = InsetRect(cellRect, cellSize * 0.2f);
                    EditorGUI.DrawRect(inner, new Color(0.35f, 0.78f, 0.95f, 0.9f));
                }
            }

            // 3. 문(Door) 위치 및 방향 표시
            foreach (var door in _preset.doors)
            {
                Rect cellRect = CellToGuiRect(door.gridPosition.x, door.gridPosition.y, minX, minY, originX, originY, cellSize);
                EditorGUI.DrawRect(cellRect, new Color(0.15f, 0.95f, 0.35f, 0.85f));
                DrawRectBorder(cellRect, Color.yellow, 1f);
            }

            // 4. 스폰 포인트 표시 (localPosition 기준)
            foreach (var sp in _preset.spawnPoints)
            {
                int gridX = Mathf.FloorToInt(sp.localPosition.x);
                int gridY = Mathf.FloorToInt(sp.localPosition.y);
                Rect cellRect = CellToGuiRect(gridX, gridY, minX, minY, originX, originY, cellSize);
                Rect dotRect = InsetRect(cellRect, Mathf.Max(1f, cellSize * 0.22f));

                EditorGUI.DrawRect(dotRect, GetSpawnColor(sp.type));
            }

            // 5. 마우스 호버 툴팁
            Event e = Event.current;
            if (outerRect.Contains(e.mousePosition) && cellSize >= 4f)
            {
                int hoverX = minX + Mathf.FloorToInt((e.mousePosition.x - originX) / cellSize);
                int hoverY = minY + Mathf.FloorToInt((originY - e.mousePosition.y) / cellSize);

                if (hoverX >= minX && hoverX <= maxX && hoverY >= minY && hoverY <= maxY)
                {
                    Rect hoverRect = CellToGuiRect(hoverX, hoverY, minX, minY, originX, originY, cellSize);
                    DrawRectBorder(hoverRect, Color.white, 1.5f);

                    string info = BuildHoverInfo(hoverX, hoverY);
                    GUI.Label(new Rect(outerRect.x + 6f, outerRect.y + 4f, outerRect.width - 12f, 18f), info, EditorStyles.whiteMiniLabel);
                }
            }

            // 범례 안내
            DrawLegend(outerRect);
        }

        private string BuildHoverInfo(int gx, int gy)
        {
            List<string> parts = new List<string> { $"셀 ({gx}, {gy})" };

            foreach (var d in _preset.doors)
            {
                if (d.gridPosition.x == gx && d.gridPosition.y == gy)
                {
                    parts.Add($"문 [{d.direction}]");
                }
            }

            foreach (var sp in _preset.spawnPoints)
            {
                if (Mathf.FloorToInt(sp.localPosition.x) == gx && Mathf.FloorToInt(sp.localPosition.y) == gy)
                {
                    parts.Add($"스폰 [{sp.type} / W{sp.waveIndex}]");
                }
            }

            return string.Join("  |  ", parts);
        }

        private void DrawLegend(Rect outerRect)
        {
            float y = outerRect.yMax - 18f;
            float x = outerRect.x + 8f;

            DrawLegendItem(ref x, y, new Color(0.15f, 0.95f, 0.35f), "문");
            DrawLegendItem(ref x, y, new Color(1f, 0.25f, 0.25f), "근접몹");
            DrawLegendItem(ref x, y, new Color(1f, 0.55f, 0.1f), "원거리몹");
            DrawLegendItem(ref x, y, Color.yellow, "상자");
            DrawLegendItem(ref x, y, Color.magenta, "보스");
        }

        private void DrawLegendItem(ref float x, float y, Color color, string label)
        {
            EditorGUI.DrawRect(new Rect(x, y + 3f, 10f, 10f), color);
            x += 13f;
            GUIContent content = new GUIContent(label);
            Vector2 size = EditorStyles.whiteMiniLabel.CalcSize(content);
            GUI.Label(new Rect(x, y, size.x + 6f, 16f), content, EditorStyles.whiteMiniLabel);
            x += size.x + 10f;
        }

        private bool TryComputeBounds(out int minX, out int maxX, out int minY, out int maxY)
        {
            minX = int.MaxValue;
            maxX = int.MinValue;
            minY = int.MaxValue;
            maxY = int.MinValue;
            bool any = false;

            foreach (var t in _preset.floorTiles)
            {
                any = true;
                if (t.position.x < minX) minX = t.position.x;
                if (t.position.x > maxX) maxX = t.position.x;
                if (t.position.y < minY) minY = t.position.y;
                if (t.position.y > maxY) maxY = t.position.y;
            }

            foreach (var t in _preset.decoTiles)
            {
                any = true;
                if (t.position.x < minX) minX = t.position.x;
                if (t.position.x > maxX) maxX = t.position.x;
                if (t.position.y < minY) minY = t.position.y;
                if (t.position.y > maxY) maxY = t.position.y;
            }

            foreach (var d in _preset.doors)
            {
                any = true;
                if (d.gridPosition.x < minX) minX = d.gridPosition.x;
                if (d.gridPosition.x > maxX) maxX = d.gridPosition.x;
                if (d.gridPosition.y < minY) minY = d.gridPosition.y;
                if (d.gridPosition.y > maxY) maxY = d.gridPosition.y;
            }

            foreach (var sp in _preset.spawnPoints)
            {
                any = true;
                int sx = Mathf.FloorToInt(sp.localPosition.x);
                int sy = Mathf.FloorToInt(sp.localPosition.y);
                if (sx < minX) minX = sx;
                if (sx > maxX) maxX = sx;
                if (sy < minY) minY = sy;
                if (sy > maxY) maxY = sy;
            }

            return any;
        }

        private Rect CellToGuiRect(int gx, int gy, int minX, int minY, float originX, float originY, float cellSize)
        {
            float px = originX + (gx - minX) * cellSize;
            float py = originY - (gy - minY + 1) * cellSize;
            return new Rect(px, py, cellSize, cellSize);
        }

        private Rect InsetRect(Rect r, float inset)
        {
            return new Rect(r.x + inset, r.y + inset, Mathf.Max(1f, r.width - inset * 2f), Mathf.Max(1f, r.height - inset * 2f));
        }

        private void DrawRectBorder(Rect rect, Color color, float thickness)
        {
            EditorGUI.DrawRect(new Rect(rect.x, rect.y, rect.width, thickness), color);
            EditorGUI.DrawRect(new Rect(rect.x, rect.yMax - thickness, rect.width, thickness), color);
            EditorGUI.DrawRect(new Rect(rect.x, rect.y, thickness, rect.height), color);
            EditorGUI.DrawRect(new Rect(rect.xMax - thickness, rect.y, thickness, rect.height), color);
        }

        private Texture2D GetTilePreviewTexture(TileBase tile)
        {
            if (tile == null) return null;
            if (_spriteIconCache.TryGetValue(tile, out Texture2D cached)) return cached;

            Texture2D tex = AssetPreview.GetAssetPreview(tile);
            if (tex == null && tile is Tile simpleTile && simpleTile.sprite != null)
            {
                tex = ExtractSpriteTexture(simpleTile.sprite);
            }

            if (tex != null)
            {
                _spriteIconCache[tile] = tex;
            }
            return tex;
        }

        private Texture2D ExtractSpriteTexture(Sprite sprite)
        {
            if (sprite == null || sprite.texture == null) return null;
            Rect r = sprite.textureRect;
            int w = Mathf.RoundToInt(r.width);
            int h = Mathf.RoundToInt(r.height);
            if (w <= 0 || h <= 0) return sprite.texture;

            // 스프라이트 아틀라스에서 해당 영역만 잘라내어 캐싱
            Texture2D cropped = new Texture2D(w, h, TextureFormat.RGBA32, false);
            cropped.filterMode = FilterMode.Point;
            try
            {
                Color[] pixels = sprite.texture.GetPixels(
                    Mathf.RoundToInt(r.x),
                    Mathf.RoundToInt(r.y),
                    w,
                    h
                );
                cropped.SetPixels(pixels);
                cropped.Apply();
                return cropped;
            }
            catch
            {
                DestroyImmediate(cropped);
                return AssetPreview.GetMiniThumbnail(sprite);
            }
        }

        private Color GetSpawnColor(SpawnPointType type)
        {
            return type switch
            {
                SpawnPointType.MonsterMelee => new Color(1f, 0.25f, 0.25f, 1f),
                SpawnPointType.MonsterRanged => new Color(1f, 0.55f, 0.1f, 1f),
                SpawnPointType.EliteMonster => new Color(0.8f, 0.2f, 1f, 1f),
                SpawnPointType.Boss => Color.magenta,
                SpawnPointType.Chest => Color.yellow,
                SpawnPointType.DestructibleProp => Color.cyan,
                SpawnPointType.PlayerStart => Color.green,
                _ => Color.white
            };
        }

        private GUIStyle CreateCenteredLabelStyle()
        {
            return new GUIStyle(EditorStyles.label)
            {
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = new Color(0.75f, 0.75f, 0.75f) }
            };
        }
    }
}
#endif