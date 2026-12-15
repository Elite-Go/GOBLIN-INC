#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace DungeonSystem.Editor
{
    [CustomEditor(typeof(RoomAuthoring))]
    public class RoomAuthoringEditor : UnityEditor.Editor
    {
        private RoomAuthoring _authoring;

        private enum EditToolMode { None, PlaceDoor, PlaceSpawnPoint }
        private EditToolMode _currentTool = EditToolMode.None;
        private DoorDirection _selectedDoorDir = DoorDirection.Up;
        private SpawnPointType _selectedSpawnType = SpawnPointType.MonsterMelee;
        private int _selectedWaveIndex = 0;

        private void OnEnable()
        {
            _authoring = (RoomAuthoring)target;
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            EditorGUILayout.Space(5);
            EditorGUILayout.LabelField("🛠️ 방 프리셋 저작 툴 (통합 타일셋 기준)", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "1. Floor Tilemap에 벽+바닥 타일을, Deco Tilemap에 장식을 그립니다.\n" +
                "2. 아래 [씬 뷰 배치 툴]을 켜고 씬에서 클릭하여 문과 스폰 위치를 찍으세요.\n" +
                "3. [프리셋 저장 (Bake)] 버튼을 누르면 SO 파일로 저장됩니다.",
                MessageType.Info);

            DrawDefaultInspector();

            EditorGUILayout.Space(10);
            DrawSceneToolPanel();

            EditorGUILayout.Space(15);
            DrawActionButtons();

            serializedObject.ApplyModifiedProperties();
        }

        private void DrawSceneToolPanel()
        {
            EditorGUILayout.BeginVertical("box");
            EditorGUILayout.LabelField("🎯 씬 뷰 빠른 배치 툴 (좌클릭: 추가 / Ctrl+좌클릭: 삭제)", EditorStyles.boldLabel);

            _currentTool = (EditToolMode)GUILayout.Toolbar((int)_currentTool, new[] { "끄기 (타일 편집)", "문(Door) 배치", "스폰 포인트 배치" });

            if (_currentTool == EditToolMode.PlaceDoor)
            {
                _selectedDoorDir = (DoorDirection)EditorGUILayout.EnumPopup("문 방향 (바깥쪽 향함)", _selectedDoorDir);
            }
            else if (_currentTool == EditToolMode.PlaceSpawnPoint)
            {
                _selectedSpawnType = (SpawnPointType)EditorGUILayout.EnumPopup("스폰 타입", _selectedSpawnType);
                _selectedWaveIndex = EditorGUILayout.IntField("웨이브 인덱스 (0=즉시)", _selectedWaveIndex);
            }

            EditorGUILayout.Space(5);
            EditorGUILayout.LabelField($"현재 배치된 문: {_authoring.editorDoors.Count}개 | 스폰 포인트: {_authoring.editorSpawnPoints.Count}개", EditorStyles.miniLabel);
            EditorGUILayout.EndVertical();
        }

        private void DrawActionButtons()
        {
            GUI.backgroundColor = new Color(0.4f, 0.9f, 0.4f);
            if (GUILayout.Button("💾 프리셋 저장 (Bake to ScriptableObject)", GUILayout.Height(36)))
            {
                BakeToPreset();
            }

            EditorGUILayout.BeginHorizontal();
            GUI.backgroundColor = new Color(0.4f, 0.7f, 1f);
            if (GUILayout.Button("📂 프리셋 불러오기 (Load)", GUILayout.Height(28)))
            {
                LoadFromPreset();
            }

            GUI.backgroundColor = new Color(1f, 0.45f, 0.45f);
            if (GUILayout.Button("🗑️ 씬 작업물 초기화 (Clear)", GUILayout.Height(28)))
            {
                if (EditorUtility.DisplayDialog("초기화 확인", "현재 씬의 타일맵과 마커 데이터를 모두 지우시겠습니까?", "지우기", "취소"))
                {
                    Undo.RecordObject(_authoring, "Clear Room Authoring");
                    _authoring.ClearAll();
                    EditorUtility.SetDirty(_authoring);
                }
            }
            EditorGUILayout.EndHorizontal();
            GUI.backgroundColor = Color.white;
        }

        private void OnSceneGUI()
        {
            if (_currentTool == EditToolMode.None || _authoring.floorTilemap == null) return;

            HandleUtility.AddDefaultControl(GUIUtility.GetControlID(FocusType.Passive));

            Event e = Event.current;
            Ray ray = HandleUtility.GUIPointToWorldRay(e.mousePosition);
            Plane xyPlane = new Plane(Vector3.forward, _authoring.transform.position);

            if (xyPlane.Raycast(ray, out float enter))
            {
                Vector3 worldPoint = ray.GetPoint(enter);
                Vector3Int cellPos = _authoring.floorTilemap.WorldToCell(worldPoint);
                Vector3 cellCenter = _authoring.floorTilemap.GetCellCenterWorld(cellPos);

                Handles.color = e.control ? Color.red : Color.green;
                Handles.DrawWireCube(cellCenter, Vector3.one);
                SceneView.RepaintAll();

                if (e.type == EventType.MouseDown && e.button == 0)
                {
                    Undo.RecordObject(_authoring, "Modify Room Marker");

                    if (_currentTool == EditToolMode.PlaceDoor)
                    {
                        if (e.control)
                            _authoring.editorDoors.RemoveAll(d => d.gridPosition == cellPos);
                        else
                        {
                            _authoring.editorDoors.RemoveAll(d => d.gridPosition == cellPos);
                            _authoring.editorDoors.Add(new DoorData { direction = _selectedDoorDir, gridPosition = cellPos });
                        }
                    }
                    else if (_currentTool == EditToolMode.PlaceSpawnPoint)
                    {
                        Vector2 localPos = _authoring.transform.InverseTransformPoint(worldPoint);
                        localPos.x = Mathf.Round(localPos.x * 2f) / 2f;
                        localPos.y = Mathf.Round(localPos.y * 2f) / 2f;

                        if (e.control)
                            _authoring.editorSpawnPoints.RemoveAll(s => Vector2.Distance(s.localPosition, localPos) < 0.4f);
                        else
                            _authoring.editorSpawnPoints.Add(new SpawnPointData { type = _selectedSpawnType, localPosition = localPos, waveIndex = _selectedWaveIndex });
                    }

                    EditorUtility.SetDirty(_authoring);
                    e.Use();
                }
            }
        }

        private void BakeToPreset()
        {
            if (_authoring.floorTilemap == null)
            {
                EditorUtility.DisplayDialog("오류", "Floor Tilemap이 연결되어 있지 않습니다.", "확인");
                return;
            }

            if (_authoring.editorDoors.Count == 0)
            {
                if (!EditorUtility.DisplayDialog("경고", "배치된 문(Door)이 하나도 없습니다. 고립된 방이 될 수 있습니다. 계속 저장할까요?", "계속 저장", "취소"))
                    return;
            }

            if (_authoring.targetPreset == null)
            {
                if (!Directory.Exists(_authoring.saveFolderPath))
                    Directory.CreateDirectory(_authoring.saveFolderPath);

                string assetPath = AssetDatabase.GenerateUniqueAssetPath($"{_authoring.saveFolderPath}/{_authoring.gameObject.name}_Preset.asset");
                RoomPresetSO newPreset = CreateInstance<RoomPresetSO>();
                AssetDatabase.CreateAsset(newPreset, assetPath);
                _authoring.targetPreset = newPreset;
            }

            RoomPresetSO preset = _authoring.targetPreset;
            Undo.RecordObject(preset, "Bake Room Preset");

            preset.roomName = _authoring.gameObject.name;
            preset.roomType = _authoring.roomType;

            _authoring.floorTilemap.CompressBounds();
            BoundsInt bounds = _authoring.floorTilemap.cellBounds;
            preset.roomSize = new Vector2Int(bounds.size.x, bounds.size.y);

            preset.floorTiles = ExtractTiles(_authoring.floorTilemap);
            preset.decoTiles = ExtractTiles(_authoring.decoTilemap);

            preset.doors = new List<DoorData>(_authoring.editorDoors);
            preset.availableDoors = DoorDirection.None;
            foreach (var door in preset.doors)
            {
                preset.availableDoors |= door.direction;
            }

            preset.spawnPoints = new List<SpawnPointData>(_authoring.editorSpawnPoints);

            EditorUtility.SetDirty(preset);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            EditorGUIUtility.PingObject(preset);
            Debug.Log($"<color=#4CFF4C>[RoomPreset]</color> '{preset.name}' 저장 완료! (타일: {preset.floorTiles.Count}개, 문: {preset.doors.Count}개, 스폰: {preset.spawnPoints.Count}개)");
            
            _authoring.targetPreset = null;
        }

        private List<TileData> ExtractTiles(Tilemap map)
        {
            List<TileData> list = new List<TileData>();
            if (map == null) return list;

            map.CompressBounds();
            BoundsInt bounds = map.cellBounds;

            foreach (Vector3Int pos in bounds.allPositionsWithin)
            {
                TileBase tile = map.GetTile(pos);
                if (tile != null)
                {
                    list.Add(new TileData { position = pos, tile = tile });
                }
            }
            return list;
        }

        private void LoadFromPreset()
        {
            if (_authoring.targetPreset == null)
            {
                EditorUtility.DisplayDialog("오류", "불러올 Target Preset을 먼저 할당해주세요.", "확인");
                return;
            }

            Undo.RecordObject(_authoring, "Load Room Preset");
            _authoring.ClearAll();

            RoomPresetSO preset = _authoring.targetPreset;
            _authoring.gameObject.name = preset.roomName;
            _authoring.roomType = preset.roomType;

            ApplyTiles(_authoring.floorTilemap, preset.floorTiles);
            ApplyTiles(_authoring.decoTilemap, preset.decoTiles);

            _authoring.editorDoors = new List<DoorData>(preset.doors);
            _authoring.editorSpawnPoints = new List<SpawnPointData>(preset.spawnPoints);

            EditorUtility.SetDirty(_authoring);
            Debug.Log($"<color=#4CC3FF>[RoomPreset]</color> '{preset.name}' 데이터를 씬으로 불러왔습니다.");
        }

        private void ApplyTiles(Tilemap map, List<TileData> tiles)
        {
            if (map == null || tiles == null) return;
            foreach (var data in tiles)
            {
                map.SetTile(data.position, data.tile);
            }
        }
    }
}
#endif