using System;
using System.Globalization;
using System.IO;
using System.Xml;
using CesiumForUnity;
using Unity.Mathematics;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace ObjAutomation
{
    /// <summary>
    /// Automatically scans a folder (e.g. <c>Assets/OBJ</c>) for sub-folders that contain
    /// an <c>metadata.xml</c> and one or more <c>.obj</c> models. It instantiates the
    /// first model found and positions it in the scene using the geographical
    /// information from <c>metadata.xml</c>.
    /// </summary>
    /// <remarks>
    /// • 当前实现在 <see cref="Start"/> 调用 <see cref="LoadAll"/>；也可在编辑器中通过组件
    ///   右键菜单或 Inspector 按钮执行。<br/>
    /// • SRS 目前仅支持 WGS-84 UTM (EPSG:326xx)；如需其他坐标系请自行扩展。<br/>
    /// • 需要场景中已有 <see cref="CesiumGeoreference"/> 作为父节点，否则位置可能不正确。
    /// </remarks>
    public class ObjMetadataLoader : MonoBehaviour
    {
        [Tooltip("Folder inside the project (relative to Assets) that contains OBJ sub-folders.")]
        public string objectsFolder = "Assets/OBJ";

        [Tooltip("Instantiate models automatically when the scene starts (or on play).")]
        public bool loadOnStart = true;

        private void Start()
        {
            if (!loadOnStart)
                return;

            // 运行时加载：在 Play Mode 进入时执行
            LoadAll();
        }

#if UNITY_EDITOR
        [ContextMenu("Load All OBJ From Folder")]
#endif
        public void LoadAll()
        {
            string projectRoot = Path.GetDirectoryName(Application.dataPath) ?? string.Empty;
            string absTarget = Path.Combine(projectRoot, objectsFolder.Replace("Assets", ""));

            if (!Directory.Exists(absTarget))
            {
                Debug.LogError($"[ObjMetadataLoader] Folder not found: {absTarget}");
                return;
            }

            foreach (string dir in Directory.GetDirectories(absTarget))
            {
                TryInstantiateFromDirectory(dir);
            }
        }

        private void TryInstantiateFromDirectory(string directoryPath)
        {
            string metadataPath = Path.Combine(directoryPath, "metadata.xml");
            if (!File.Exists(metadataPath))
                return; // 该文件夹不是一个模型单元

            if (!TryParseMetadata(metadataPath, out double lon, out double lat, out double height))
            {
                Debug.LogWarning($"[ObjMetadataLoader] Unable to parse metadata: {metadataPath}");
                return;
            }

            // 查找第一个 .obj
            string[] objFiles = Directory.GetFiles(directoryPath, "*.obj", SearchOption.AllDirectories);
            if (objFiles.Length == 0)
                return;

            string objPathAbsolute = objFiles[0];
            string objPathRelative = "Assets" + objPathAbsolute.Replace(Application.dataPath, string.Empty).Replace("\\", "/");

#if UNITY_EDITOR
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(objPathRelative);
            if (prefab == null)
            {
                Debug.LogWarning($"[ObjMetadataLoader] Failed to load asset: {objPathRelative}");
                return;
            }
            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, this.transform);
#else
            GameObject prefab = Resources.Load<GameObject>(Path.GetFileNameWithoutExtension(objPathRelative));
            if (prefab == null)
                return;
            GameObject instance = Instantiate(prefab, this.transform);
#endif
            instance.name = Path.GetFileNameWithoutExtension(directoryPath);

            CesiumGlobeAnchor anchor = instance.GetComponent<CesiumGlobeAnchor>();
            if (anchor == null)
                anchor = instance.AddComponent<CesiumGlobeAnchor>();

            anchor.longitudeLatitudeHeight = new double3(lon, lat, height);

            Debug.Log($"[ObjMetadataLoader] Loaded {instance.name} → Lon/Lan/H: {lon:F6}, {lat:F6}, {height:F2}");
        }

        #region Metadata & Coordinate Conversion

        private static bool TryParseMetadata(string xmlPath, out double lon, out double lat, out double height)
        {
            lon = lat = height = 0.0;
            try
            {
                XmlDocument doc = new XmlDocument();
                doc.Load(xmlPath);

                string srs = doc.SelectSingleNode("//SRS")?.InnerText.Trim() ?? string.Empty;
                string origin = doc.SelectSingleNode("//SRSOrigin")?.InnerText.Trim() ?? string.Empty;

                if (string.IsNullOrEmpty(srs) || string.IsNullOrEmpty(origin))
                    return false;

                string[] parts = origin.Split(',');
                if (parts.Length < 3)
                    return false;

                double easting = double.Parse(parts[0], CultureInfo.InvariantCulture);
                double northing = double.Parse(parts[1], CultureInfo.InvariantCulture);
                height = double.Parse(parts[2], CultureInfo.InvariantCulture);

                // 仅处理 UTM WGS-84：EPSG:326xx (北半球) 或 EPSG:327xx (南半球)
                if (srs.StartsWith("EPSG:326") || srs.StartsWith("EPSG:327"))
                {
                    int zone = int.Parse(srs.Substring(5)); // 32651 -> 51
                    bool northHemisphere = srs.StartsWith("EPSG:326");

                    UTMToLatLon(easting, northing, zone, northHemisphere, out lat, out lon);
                    return true;
                }

                return false;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[ObjMetadataLoader] Exception while parsing {xmlPath}: {ex.Message}");
                return false;
            }
        }

        // WGS-84 ellipsoid params
        private const double a = 6378137.0;
        private const double e = 0.081819191;
        private const double e1sq = 0.006739497;
        private const double k0 = 0.9996;

        private static void UTMToLatLon(double utmEasting, double utmNorthing, int zoneNumber, bool isNorthernHemisphere, out double lat, out double lon)
        {
            double x = utmEasting - 500000.0; // 移除经度偏移
            double y = utmNorthing;
            if (!isNorthernHemisphere)
                y -= 10000000.0;

            double m = y / k0;
            double mu = m / (a * (1 - Math.Pow(e, 2) / 4 - 3 * Math.Pow(e, 4) / 64 - 5 * Math.Pow(e, 6) / 256));
            double e1 = (1 - Math.Sqrt(1 - Math.Pow(e, 2))) / (1 + Math.Sqrt(1 - Math.Pow(e, 2)));

            double j1 = 3 * e1 / 2 - 27 * Math.Pow(e1, 3) / 32;
            double j2 = 21 * Math.Pow(e1, 2) / 16 - 55 * Math.Pow(e1, 4) / 32;
            double j3 = 151 * Math.Pow(e1, 3) / 96;
            double j4 = 1097 * Math.Pow(e1, 4) / 512;

            double fp = mu + j1 * Math.Sin(2 * mu) + j2 * Math.Sin(4 * mu) + j3 * Math.Sin(6 * mu) + j4 * Math.Sin(8 * mu);

            double sinfp = Math.Sin(fp);
            double cosfp = Math.Cos(fp);
            double tanfp = Math.Tan(fp);

            double c1 = e1sq * Math.Pow(cosfp, 2);
            double t1 = Math.Pow(tanfp, 2);
            double r1 = a * (1 - Math.Pow(e, 2)) / Math.Pow(1 - Math.Pow(e * sinfp, 2), 1.5);
            double n1 = a / Math.Sqrt(1 - Math.Pow(e * sinfp, 2));

            double d = x / (n1 * k0);

            // 经度原点（zone central meridian）
            double longOrigin = (zoneNumber - 1) * 6 - 180 + 3;

            // 计算纬度
            double q1 = n1 * tanfp / r1;
            double q2 = (d * d) / 2;
            double q3 = (5 + 3 * t1 + 10 * c1 - 4 * c1 * c1 - 9 * e1sq) * Math.Pow(d, 4) / 24;
            double q4 = (61 + 90 * t1 + 298 * c1 + 45 * t1 * t1 - 252 * e1sq - 3 * c1 * c1) * Math.Pow(d, 6) / 720;
            double latRad = fp - q1 * (q2 - q3 + q4);

            // 计算经度
            double q5 = d;
            double q6 = (1 + 2 * t1 + c1) * Math.Pow(d, 3) / 6;
            double q7 = (5 - 2 * c1 + 28 * t1 - 3 * c1 * c1 + 8 * e1sq + 24 * t1 * t1) * Math.Pow(d, 5) / 120;
            double lonRad = (q5 - q6 + q7) / cosfp;

            lat = latRad * Mathf.Rad2Deg;
            lon = longOrigin + lonRad * Mathf.Rad2Deg;
        }
        #endregion
    }
} 