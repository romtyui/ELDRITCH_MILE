using System.Collections.Generic;
using UnityEngine;

namespace EldritchMile.Core
{
    /// <summary>
    /// 【Terrain 擺法】讓節點長在**地圖真的畫出來的地形**上。
    ///
    /// ────────────────────────────────────────────────────────
    /// 為什麼前一版還是像「灑在紙上」：它完全不看底圖。
    /// 底下畫著海、河、等高線，節點卻可能正好站在水中央 ——
    /// 那一眼就看得出是程式亂放的，不是地標。
    ///
    /// 這一版分三步，每一步解一個具體抱怨：
    ///   ① **適宜度圖**（水域不放、海岸加權）→ 「像真實的地圖」
    ///   ② **best-candidate 取樣**（藍雜訊）→ 解「擠在一起」
    ///   ③ **Delaunay 三角化連線** → 連線**保證不交叉**（三角化是平面圖），
    ///      而且每個節點自然會有數個鄰居 → 「選擇更自由」
    ///
    /// 【業界對照】這一套是 Amit Patel（Red Blob Games）那篇
    /// Polygonal Map Generation 的簡化版：他用 Poisson disc 取點、
    /// Voronoi/Delaunay 建拓撲，再依地形分類。差別是我們的地形不是
    /// 程式生成的，而是**直接讀美術畫好的底圖**。
    /// </summary>
    public static partial class MapGenerator
    {
        /// <summary>
        /// 地形適宜度。0 = 不能放（水），越大越想放。
        /// 解析度刻意壓到 128 —— 2048 的原圖逐點掃是幾百萬次，
        /// 而我們只需要「這一帶能不能站人」的精度。
        /// </summary>
        private class Suitability
        {
            public const int Res = 128;

            public float[,] weight = new float[Res, Res];
            public bool[,] water = new bool[Res, Res];
            public bool anyLand;

            /// <summary>xPercent / yPercent（0~100）換算成格子座標。</summary>
            public static Vector2Int ToCell(Vector2 pct)
            {
                return new Vector2Int(
                    Mathf.Clamp(Mathf.RoundToInt(pct.x / 100f * (Res - 1)), 0, Res - 1),
                    Mathf.Clamp(Mathf.RoundToInt(pct.y / 100f * (Res - 1)), 0, Res - 1));
            }

            public float At(Vector2 pct)
            {
                Vector2Int c = ToCell(pct);
                return weight[c.x, c.y];
            }
        }

        /// <summary>
        /// 掃一次底圖建適宜度。
        ///
        /// 【為什麼海岸要加權】真實地圖上的聚落幾乎都貼著水 ——
        /// 港口、渡口、水源。均勻灑點看起來像抽樣調查，不像村落。
        ///
        /// 【距水距離用 BFS 而不是逐點量】逐點對所有水格算距離是 O(n²)，
        /// 128×128 就要一億次。多源 BFS 一次掃完，是 O(n)。
        /// </summary>
        private static Suitability BuildSuitability(MapGenerationSettings s)
        {
            var su = new Suitability();
            int R = Suitability.Res;

            Texture2D tex = s.terrainMap;
            if (tex == null) return null;

            if (!tex.isReadable)
            {
                Debug.LogWarning(
                    "[地圖生成] 地形底圖「" + tex.name + "」沒有打開 Read/Write，讀不到像素。"
                    + " 這一次退回 Organic 擺法。");
                return null;
            }

            // ── 水陸判定 ──
            var frontier = new Queue<Vector2Int>();
            var dist = new int[R, R];
            for (int y = 0; y < R; y++)
                for (int x = 0; x < R; x++)
                {
                    // 格子是「節點區域」的格子，要換算到地形圖上實際對應的位置（見 terrainSampleArea）
                    Vector2 uv = s.TerrainUv(new Vector2(100f * x / (R - 1), 100f * y / (R - 1)));
                    Color c = tex.GetPixelBilinear(uv.x, uv.y);
                    float lum = c.r * 0.299f + c.g * 0.587f + c.b * 0.114f;

                    bool isWater = lum < s.waterThreshold;
                    su.water[x, y] = isWater;
                    dist[x, y] = isWater ? 0 : int.MaxValue;

                    if (isWater) frontier.Enqueue(new Vector2Int(x, y));
                    else su.anyLand = true;
                }

            if (!su.anyLand)
            {
                Debug.LogWarning("[地圖生成] 地形底圖整張都低於 Water Threshold（"
                    + s.waterThreshold + "），沒有陸地可以站。這一次退回 Organic 擺法。");
                return null;
            }

            // ── 多源 BFS：每一格離最近的水有多遠 ──
            int[] dx = new int[] { 1, -1, 0, 0 };
            int[] dy = new int[] { 0, 0, 1, -1 };
            while (frontier.Count > 0)
            {
                Vector2Int p = frontier.Dequeue();
                for (int k = 0; k < 4; k++)
                {
                    int nx = p.x + dx[k], ny = p.y + dy[k];
                    if (nx < 0 || ny < 0 || nx >= R || ny >= R) continue;
                    if (dist[nx, ny] != int.MaxValue) continue;

                    dist[nx, ny] = dist[p.x, p.y] + 1;
                    frontier.Enqueue(new Vector2Int(nx, ny));
                }
            }

            // ── 換算成權重 ──
            float coastCells = Mathf.Max(1f, s.coastRange / 100f * R);
            for (int y = 0; y < R; y++)
                for (int x = 0; x < R; x++)
                {
                    if (su.water[x, y]) { su.weight[x, y] = 0f; continue; }

                    // 貼著水的那一圈也不放 —— 節點會有一半泡在水裡
                    if (dist[x, y] <= 1) { su.weight[x, y] = 0f; continue; }

                    float d = dist[x, y];
                    float near = Mathf.Clamp01(1f - (d - 2f) / coastCells);   // 1 = 緊鄰海岸
                    su.weight[x, y] = Mathf.Lerp(1f, s.coastBias, near);
                }

            return su;
        }

        // ==========================================
        // 取樣：best-candidate（藍雜訊）
        // ==========================================

        /// <summary>
        /// 每放一個點，先隨機丟 K 個候選，挑「離已放的點最遠 × 地形分數最高」那一個。
        ///
        /// 【為什麼不是純隨機】純隨機會結塊 —— 那就是「擠在一起」的來源。
        /// 隨機分佈本來就會有空洞和團塊，人眼一看就覺得亂而不是自然。
        ///
        /// 【為什麼不是 Poisson disc】Poisson 要指定固定半徑，
        /// 但我們要的密度隨地形變（海岸密、內陸疏）。best-candidate
        /// 用「離最近鄰居的距離」當分數，密度自然跟著權重走，而且
        /// 節點數是我們說了算 —— Poisson 是生到滿為止，數量不好控。
        ///
        /// 【K 越大越均勻】K=1 等於純隨機，K→∞ 逼近完美藍雜訊。
        /// 24 已經看不太出結塊了。
        /// </summary>
        private static List<Vector2> SampleTerrain(
            Suitability su, MapGenerationSettings s, System.Random rng, int count)
        {
            var picked = new List<Vector2>();
            int K = Mathf.Max(1, s.candidatesPerNode);

            float marginX = s.horizontalMargin * 0.5f;
            float marginY = 6f;

            for (int n = 0; n < count; n++)
            {
                Vector2 best = Vector2.zero;
                float bestScore = -1f;

                for (int k = 0; k < K; k++)
                {
                    var c = new Vector2(
                        Mathf.Lerp(marginX, 100f - marginX, (float)rng.NextDouble()),
                        Mathf.Lerp(marginY, 100f - marginY, (float)rng.NextDouble()));

                    float w = su.At(c);
                    if (w <= 0f) continue;              // 粗篩：格子是水

                    // ⚠️ 粗篩不夠。適宜度圖只有 128x128，一格代表原圖 16x16 像素，
                    //    平均起來是陸地、實際落點卻可能正好在河道上。
                    //    最後一定要拿原圖再驗一次
                    if (IsWaterExact(s, c)) continue;

                    // 離最近的已放點多遠。第一個點沒有鄰居，給一個大值
                    float nearest = float.MaxValue;
                    for (int i = 0; i < picked.Count; i++)
                    {
                        float d = (picked[i] - c).sqrMagnitude;
                        if (d < nearest) nearest = d;
                    }
                    if (picked.Count == 0) nearest = 10000f;

                    // 太近的不要 —— 節點擠在一起，棋子會互相疊住（2026-10-25 要求間隔更寬）
                    if (s.minNodeSpacing > 0f && nearest < s.minNodeSpacing * s.minNodeSpacing) continue;

                    float score = Mathf.Sqrt(nearest) * w;
                    if (score <= bestScore) continue;

                    bestScore = score;
                    best = c;
                }

                // K 個候選全在水裡 —— 放寬到「只要不是水就好」再試一輪
                // （有間隔限制時不放寬：放寬就等於不限制了。放不下就停在這個數量）
                if (bestScore < 0f && s.minNodeSpacing <= 0f)
                {
                    for (int k = 0; k < K * 4 && bestScore < 0f; k++)
                    {
                        var c = new Vector2(
                            Mathf.Lerp(marginX, 100f - marginX, (float)rng.NextDouble()),
                            Mathf.Lerp(marginY, 100f - marginY, (float)rng.NextDouble()));
                        if (su.At(c) <= 0f) continue;
                        if (IsWaterExact(s, c)) continue;
                        best = c; bestScore = 0f;
                    }
                }

                if (bestScore < 0f) break;    // 真的放不下了，少幾個節點也比放進海裡好
                picked.Add(best);
            }

            return picked;
        }

        /// <summary>拿原圖精確判斷這個點是不是水。粗篩之後的最後一道關。</summary>
        private static bool IsWaterExact(MapGenerationSettings s, Vector2 pct)
        {
            if (s.terrainMap == null || !s.terrainMap.isReadable) return false;

            Vector2 uv = s.TerrainUv(pct);
            Color c = s.terrainMap.GetPixelBilinear(uv.x, uv.y);
            float lum = c.r * 0.299f + c.g * 0.587f + c.b * 0.114f;
            return lum < s.waterThreshold;
        }

        // ==========================================
        // 分層：依「離起點多遠」而不是格線
        // ==========================================

        /// <summary>
        /// 用**三角圖上的 BFS 跳數**當層數，而不是直線距離。
        ///
        /// 【為什麼這件事很關鍵】前一版照直線距離分桶，結果一個節點的
        /// 三角化鄰居常常全部落在同一桶 —— 那個節點就沒有「往前」的邊，
        /// 只好補一條最近的，而補出來的線不在三角圖上，**平面性就破了**。
        /// 實測：三角化本身 0 交叉，補完洞變成每張圖 3.5 處。
        ///
        /// 改用 BFS 跳數之後這在定義上不可能發生：跳數 k 的節點一定有一個
        /// 鄰居跳數是 k-1（BFS 就是這樣走到它的）。所以連線只留「跳數差 1」，
        /// **完全不需要補洞，也就完全不會交叉**。
        ///
        /// 【一場 run 有多長】= 最大跳數。節點越多跳數越多，
        /// 所以節點數就是用來逼近 mapLayers 的旋鈕。
        /// </summary>
        private static int[] LayersByHops(List<Vector2> pts, List<List<int>> adj, out int maxHop)
        {
            int n = pts.Count;
            var hop = new int[n];
            for (int i = 0; i < n; i++) hop[i] = -1;

            int start = 0;
            for (int i = 1; i < n; i++) if (pts[i].y < pts[start].y) start = i;

            var q = new Queue<int>();
            hop[start] = 0;
            q.Enqueue(start);
            maxHop = 0;

            while (q.Count > 0)
            {
                int cur = q.Dequeue();
                for (int k = 0; k < adj[cur].Count; k++)
                {
                    int nb = adj[cur][k];
                    if (hop[nb] >= 0) continue;
                    hop[nb] = hop[cur] + 1;
                    if (hop[nb] > maxHop) maxHop = hop[nb];
                    q.Enqueue(nb);
                }
            }

            // ⚠️ 這裡**故意不補** hop < 0。濾掉長邊之後圖可能斷開，
            //    -1 就是「連不到起點」的記號，呼叫端要靠它把那些點丟掉
            return hop;
        }

        /// <summary>
        /// 首領固定位置時的分層（2026-11-23）：
        ///   1. 先算每個點離首領幾步，**離首領最遠的那一點當起點**（一樣遠就取最下面的）
        ///   2. 再照舊從起點 BFS 分層 —— 所有點都從起點走得到，節點數跟舊版差不多
        ///   3. 首領所在的那一層就是最後一層；比首領還深的點（在首領背後）丟掉
        /// 同一層的其他點會先被擲成 Boss，之後由 CollapseToSingleBoss 指定首領那一點、其餘降級。
        ///
        /// （第一版是「層數 ＝ 離首領幾步倒著算」，但那樣從起點走不到的點太多，
        ///   刪完只剩一半節點 —— 實測 35 → 15，放棄。）
        /// </summary>
        private static int[] LayersFromFarStart(List<Vector2> pts, List<List<int>> adj, int boss, out int maxHop)
        {
            int n = pts.Count;
            var dist = Bfs(adj, boss, n);

            int start = -1;
            for (int i = 0; i < n; i++)
            {
                if (dist[i] < 0) continue;
                if (start < 0 || dist[i] > dist[start] || (dist[i] == dist[start] && pts[i].y < pts[start].y)) start = i;
            }

            var hop = Bfs(adj, start, n);
            int bossHop = hop[boss];
            for (int i = 0; i < n; i++) if (hop[i] > bossHop) hop[i] = -1;

            maxHop = bossHop;
            return hop;
        }

        private static int[] Bfs(List<List<int>> adj, int from, int n)
        {
            var d = new int[n];
            for (int i = 0; i < n; i++) d[i] = -1;
            if (from < 0) return d;
            var q = new Queue<int>();
            d[from] = 0;
            q.Enqueue(from);
            while (q.Count > 0)
            {
                int cur = q.Dequeue();
                for (int k = 0; k < adj[cur].Count; k++)
                {
                    int nb = adj[cur][k];
                    if (d[nb] >= 0) continue;
                    d[nb] = d[cur] + 1;
                    q.Enqueue(nb);
                }
            }
            return d;
        }

        // ==========================================
        // 連線：Delaunay 三角化
        // ==========================================

        /// <summary>
        /// Bowyer–Watson 增量三角化。
        ///
        /// 【為什麼是它】Delaunay 三角化是**平面圖** —— 邊除了端點以外不會相交。
        /// 前一版花了三輪在修交叉，這裡是從根本上不可能交叉。
        /// 而且它連的是「幾何上真正相鄰」的點，那正是玩家心裡的「下一站」。
        /// </summary>
        private static List<int[]> Delaunay(List<Vector2> pts)
        {
            var tris = new List<int[]>();
            int n = pts.Count;
            if (n < 3) return tris;

            var work = new List<Vector2>(pts);
            work.Add(new Vector2(-1000f, -1000f));
            work.Add(new Vector2(3000f, -1000f));
            work.Add(new Vector2(-1000f, 3000f));
            tris.Add(new int[] { n, n + 1, n + 2 });

            for (int i = 0; i < n; i++)
            {
                var bad = new List<int[]>();
                for (int t = 0; t < tris.Count; t++)
                    if (InCircumcircle(work[i], work[tris[t][0]], work[tris[t][1]], work[tris[t][2]]))
                        bad.Add(tris[t]);

                var edges = new List<int[]>();
                for (int b = 0; b < bad.Count; b++)
                {
                    int[] tr = bad[b];
                    AddEdge(edges, tr[0], tr[1]);
                    AddEdge(edges, tr[1], tr[2]);
                    AddEdge(edges, tr[2], tr[0]);
                }
                for (int b = 0; b < bad.Count; b++) tris.Remove(bad[b]);

                for (int e = 0; e < edges.Count; e++)
                    if (edges[e] != null) tris.Add(new int[] { edges[e][0], edges[e][1], i });
            }

            var keep = new List<int[]>();
            for (int t = 0; t < tris.Count; t++)
            {
                int[] tr = tris[t];
                if (tr[0] >= n || tr[1] >= n || tr[2] >= n) continue;
                keep.Add(tr);
            }
            return keep;
        }

        /// 邊出現第二次就把兩次都作廢 —— 剩下的就是壞三角形的邊界
        private static void AddEdge(List<int[]> edges, int a, int b)
        {
            for (int i = 0; i < edges.Count; i++)
            {
                if (edges[i] == null) continue;
                if ((edges[i][0] == a && edges[i][1] == b) || (edges[i][0] == b && edges[i][1] == a))
                {
                    edges[i] = null;
                    return;
                }
            }
            edges.Add(new int[] { a, b });
        }

        private static bool InCircumcircle(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            float ax = a.x - p.x, ay = a.y - p.y;
            float bx = b.x - p.x, by = b.y - p.y;
            float cx = c.x - p.x, cy = c.y - p.y;

            float det =
                (ax * ax + ay * ay) * (bx * cy - cx * by)
              - (bx * bx + by * by) * (ax * cy - cx * ay)
              + (cx * cx + cy * cy) * (ax * by - bx * ay);

            // 環繞方向決定符號，先判方向才不會被順逆時針影響
            float orient = (b.x - a.x) * (c.y - a.y) - (c.x - a.x) * (b.y - a.y);
            return orient > 0 ? det > 0 : det < 0;
        }

        // ==========================================
        // 入口
        // ==========================================

        /// <summary>
        /// 把長度超過 maxDist 的邊濾掉。
        ///
        /// Delaunay 的外圍邊（凸包附近）本來就會很長 —— 那些邊在畫面上
        /// 是橫跨半張圖的斜線，看起來像結構圖的輔助線而不是路。
        ///
        /// 副作用是好的：邊短了之後要走更多步才到得了對岸，
        /// **BFS 跳數自然變多**，也就是一場 run 變長。
        /// </summary>
        private static List<List<int>> FilterByLength(
            List<List<int>> adj, List<Vector2> pts, float maxDist)
        {
            var outAdj = new List<List<int>>();
            float max2 = maxDist * maxDist;

            for (int i = 0; i < adj.Count; i++)
            {
                var row = new List<int>();
                for (int k = 0; k < adj[i].Count; k++)
                {
                    int nb = adj[i][k];
                    if ((pts[nb] - pts[i]).sqrMagnitude > max2) continue;
                    row.Add(nb);
                }
                outAdj.Add(row);
            }
            return outAdj;
        }

        /// <summary>三角形清單 → 每個點的鄰居清單。分層與連線都靠它。</summary>
        private static List<List<int>> BuildAdjacency(List<int[]> tris, int n)
        {
            var adj = new List<List<int>>();
            for (int i = 0; i < n; i++) adj.Add(new List<int>());

            for (int t = 0; t < tris.Count; t++)
            {
                int[] tr = tris[t];
                for (int a = 0; a < 3; a++)
                    for (int b = 0; b < 3; b++)
                    {
                        if (a == b) continue;
                        if (!adj[tr[a]].Contains(tr[b])) adj[tr[a]].Add(tr[b]);
                    }
            }
            return adj;
        }

        private static MapData GenerateTerrain(MapGenerationSettings s, System.Random rng)
        {
            Suitability su = BuildSuitability(s);
            if (su == null) return GenerateOrganic(s, rng);   // 底圖有問題就退回上一版

            int depths = Mathf.Max(3, s.mapLayers);
            // ⚠️ 節點數決定圖的**直徑**，而直徑就是一場 run 有多長。
            //    Delaunay 圖的直徑大約是 sqrt(N)，所以要 8 層得要 N≈50 上下。
            //    玩家只會走過其中一條路徑（約 mapLayers 站），其餘是沒選的岔路
            int count = s.terrainNodeCount > 0
                ? s.terrainNodeCount
                : Mathf.Clamp(depths * depths / 2 + depths, depths * 2, 60);

            List<Vector2> pts = SampleTerrain(su, s, rng, count);
            if (pts.Count < 3) return GenerateOrganic(s, rng);

            // 首領固定位置：把那一點放進去（周圍的取樣點讓開），之後層數改成「離首領幾步」倒著算
            int bossIdx = -1;
            if (s.fixBossPosition)
            {
                Vector2 bp = s.BossPercent;
                pts.RemoveAll(p => (p - bp).magnitude < s.bossClearRadius);
                pts.Add(bp);
                bossIdx = pts.Count - 1;
            }

            // ⚠️ 先三角化，再用圖上的跳數分層。順序不能反 —— 見 LayersByHops
            List<int[]> tris = Delaunay(pts);
            List<List<int>> adjAll = BuildAdjacency(tris, pts.Count);

            // ⚠️ **把太長的邊濾掉**，這一步同時解兩件事：
            //    ① 三角化的外圍邊本來就很長，畫出來是橫跨半張圖的斜線
            //    ② 邊短了之後要走更多步才到得了對岸 → BFS 跳數變多 → 層數接近 mapLayers
            //    不濾的話 40 個節點只會有 4 層，每層 10 個，「下一層」的鄰居隔半張圖
            List<List<int>> adj = FilterByLength(adjAll, pts, s.maxLinkDistance);

            int maxHop;
            int[] hop = bossIdx >= 0
                ? LayersFromFarStart(pts, adj, bossIdx, out maxHop)
                : LayersByHops(pts, adj, out maxHop);

            // 濾完之後圖可能斷開 —— 連不到起點的那些點直接不要，
            // 硬留著就是玩家永遠走不到的節點
            var remap = new int[pts.Count];
            for (int i = 0; i < pts.Count; i++) remap[i] = -1;

            var map = new MapData();
            var nodes = new List<RunNodeData>();
            var keptPts = new List<Vector2>();
            var keptLayer = new List<int>();

            for (int i = 0; i < pts.Count; i++)
            {
                if (hop[i] < 0) continue;

                remap[i] = nodes.Count;
                keptPts.Add(pts[i]);
                keptLayer.Add(hop[i]);

                var d = new RunNodeData
                {
                    nodeId = "Node_" + hop[i] + "_" + i,
                    kind = PickKind(s, rng, hop[i], maxHop + 1),
                    layer = hop[i],
                    dressingSeed = rng.Next(),
                    xPercent = pts[i].x,
                    yPercent = pts[i].y,
                };
                nodes.Add(d);
                map.allNodes.Add(d);
            }

            if (nodes.Count < 3) return GenerateOrganic(s, rng);

            // 鄰接表換成新的索引
            var adjK = new List<List<int>>();
            for (int i = 0; i < nodes.Count; i++) adjK.Add(new List<int>());
            for (int i = 0; i < pts.Count; i++)
            {
                if (remap[i] < 0) continue;
                for (int k = 0; k < adj[i].Count; k++)
                {
                    int nb = adj[i][k];
                    if (remap[nb] < 0) continue;
                    adjK[remap[i]].Add(remap[nb]);
                }
            }

            pts = keptPts;
            adj = adjK;
            int[] layer = keptLayer.ToArray();

            // 只留「跳數差剛好 1」的三角化邊。因為層數就是 BFS 跳數，
            // 每個節點必然有前有後 —— 不需要補洞，平面性完整保留
            if (s.linkMode == TerrainLinkMode.Lanes
                && LinkLanes(nodes, pts, layer, adj, maxHop, s, rng, bossIdx >= 0 ? remap[bossIdx] : -1))
            {
                // 不在路線上的節點已經沒有任何邊 —— 交給 RemoveStrandedNodes 一起收掉
                RemoveStrandedNodes(map, maxHop);
            }
            else if (s.linkMode == TerrainLinkMode.SpanningTree || s.linkMode == TerrainLinkMode.Lanes)
            {
                for (int i = 0; i < nodes.Count; i++) nodes[i].nextNodeIds.Clear();
                // 先只連必要的，再依機率加回 —— 順序與 Triangulation 相反，見那一支的說明
                LinkSpanningTree(nodes, pts, layer, adj, maxHop, s, rng);

                // ⚠️ 這一行不能省。主幹只保證「有比自己深的鄰居就連過去」，
                //    但 BFS 樹的葉子整圈鄰居都不比自己深 —— 那就是死路。
                //    實測少了這一行有 1046 個死路節點
                EnsureReachesGoal(nodes, layer, adj, maxHop);
                CollapseToSingleBoss(nodes, layer, adj, maxHop, s, rng, bossIdx >= 0 ? remap[bossIdx] : -1);
                RemoveStrandedNodes(map, maxHop);
            }
            else
            {
                var seen = new HashSet<long>();
                for (int t = 0; t < tris.Count; t++)
                {
                    int[] tr = tris[t];
                    HopLink(nodes, layer, tr[0], tr[1], seen);
                    HopLink(nodes, layer, tr[1], tr[2], seen);
                    HopLink(nodes, layer, tr[2], tr[0], seen);
                }

                PruneLinks(nodes, s.maxForwardLinks);
                EnsureReachesGoal(nodes, layer, adj, maxHop);
                CollapseToSingleBoss(nodes, layer, adj, maxHop, s, rng, bossIdx >= 0 ? remap[bossIdx] : -1);
                RemoveStrandedNodes(map, maxHop);
            }
            return map;
        }

        /// <summary>
        /// 整張圖只留**一個** Boss，其他節點全部要走得到它。
        ///
        /// ────────────────────────────────────────────────────────
        /// 【為什麼】BFS 最深那一層通常不只一個點（實測平均 2.4 個），以前全部都變成 Boss。
        /// 每個節點都走得到「某一個」Boss，但玩家看到的是遠方那一個 Boss ——
        /// 在岔路選了另一邊，最後到的是另一個 Boss，看起來就像「這條路到不了 Boss」
        /// （2026-09-14 試玩回報）。而且每一個 Boss 都會結束這一場 run，終點不唯一。
        ///
        /// 【挑哪一個】目前走得到它的節點最多的那一個 —— 需要補邊、需要刪掉的最少。
        /// 其他 Boss 降級成一般節點（重新擲種類），再補邊讓它們接到留下的 Boss。
        /// 補不到的由接下來的 RemoveStrandedNodes 拿掉。
        /// </summary>
        private static void CollapseToSingleBoss(
            List<RunNodeData> nodes, int[] layer, List<List<int>> adj, int maxHop,
            MapGenerationSettings s, System.Random rng, int forcedBoss = -1)
        {
            if (maxHop < 2) return;   // 太淺的圖降級後會又擲到 Boss，不處理

            int n = nodes.Count;
            var ids = new Dictionary<string, int>();
            for (int i = 0; i < n; i++) ids[nodes[i].nodeId] = i;

            // 反向鄰接：誰連到我
            var incoming = new List<List<int>>();
            for (int i = 0; i < n; i++) incoming.Add(new List<int>());
            for (int i = 0; i < n; i++)
                for (int k = 0; k < nodes[i].nextNodeIds.Count; k++)
                {
                    int j;
                    if (ids.TryGetValue(nodes[i].nextNodeIds[k], out j)) incoming[j].Add(i);
                }

            int boss = -1, bestReach = -1;

            // 首領固定位置（2026-11-23）：直接指定那一點，不用比誰走得到的人多
            if (forcedBoss >= 0 && forcedBoss < n)
            {
                boss = forcedBoss;
                nodes[boss].kind = MapNodeKind.Boss;
                bestReach = int.MaxValue;
            }

            for (int i = 0; i < n && forcedBoss < 0; i++)
            {
                if (nodes[i].kind != MapNodeKind.Boss) continue;
                int reach = CountAncestors(incoming, i, n);
                if (reach <= bestReach) continue;
                bestReach = reach;
                boss = i;
            }
            if (boss < 0) return;

            var goal = new bool[n];
            goal[boss] = true;

            for (int i = 0; i < n; i++)
            {
                if (i == boss || nodes[i].kind != MapNodeKind.Boss) continue;

                // layer 傳 maxHop - 1、layerCount 傳 maxHop + 1 → PickKind 不會再給 Boss
                nodes[i].kind = PickKind(s, rng, maxHop - 1, maxHop + 1);
            }

            EnsureReachesGoal(nodes, layer, adj, goal);
        }

        /// <summary>沿著入邊往回走，有幾個節點走得到 from。</summary>
        private static int CountAncestors(List<List<int>> incoming, int from, int n)
        {
            var seen = new bool[n];
            var stack = new Stack<int>();
            stack.Push(from);
            seen[from] = true;
            int count = 0;

            while (stack.Count > 0)
            {
                int cur = stack.Pop();
                for (int k = 0; k < incoming[cur].Count; k++)
                {
                    int p = incoming[cur][k];
                    if (seen[p]) continue;
                    seen[p] = true;
                    count++;
                    stack.Push(p);
                }
            }
            return count;
        }

        /// <summary>
        /// 拿掉「走不到終點」或「從起點走不到」的節點，連同指向它們的邊。
        ///
        /// 【為什麼需要】EnsureReachesGoal 加了防迴圈的條件之後，有些死路找不到
        /// 合法的出口（鄰居全都走得回自己）。實測 300 張圖約 455 個。
        /// 硬接一條就是迴圈，不接就是死路 —— 兩個都比「這個岔路口不存在」糟。
        ///
        /// 刪掉一個節點可能讓前一站也變成死路，所以反覆做到穩定為止。
        /// </summary>
        private static void RemoveStrandedNodes(MapData map, int maxHop)
        {
            List<RunNodeData> nodes = map.allNodes;

            for (int guard = 0; guard < 64; guard++)
            {
                var ids = new Dictionary<string, int>();
                for (int i = 0; i < nodes.Count; i++) ids[nodes[i].nodeId] = i;

                int n = nodes.Count;

                // 往前：走得到終點嗎
                // 終點是 Boss，不是「最深那一層」—— 單一 Boss 之後最深層還有一般節點
                var toGoal = new bool[n];
                for (int i = 0; i < n; i++) if (nodes[i].kind == MapNodeKind.Boss) toGoal[i] = true;

                bool changed = true;
                while (changed)
                {
                    changed = false;
                    for (int i = 0; i < n; i++)
                    {
                        if (toGoal[i]) continue;
                        List<string> next = nodes[i].nextNodeIds;
                        for (int k = 0; k < next.Count; k++)
                        {
                            int j;
                            if (!ids.TryGetValue(next[k], out j) || !toGoal[j]) continue;
                            toGoal[i] = true; changed = true; break;
                        }
                    }
                }

                // 往後：從起點走得到嗎
                var fromStart = new bool[n];
                var queue = new Queue<int>();
                for (int i = 0; i < n; i++)
                    if (nodes[i].layer == 0) { fromStart[i] = true; queue.Enqueue(i); }

                while (queue.Count > 0)
                {
                    int c = queue.Dequeue();
                    List<string> next = nodes[c].nextNodeIds;
                    for (int k = 0; k < next.Count; k++)
                    {
                        int j;
                        if (!ids.TryGetValue(next[k], out j) || fromStart[j]) continue;
                        fromStart[j] = true;
                        queue.Enqueue(j);
                    }
                }

                var dead = new HashSet<string>();
                for (int i = 0; i < n; i++)
                    if (!toGoal[i] || !fromStart[i]) dead.Add(nodes[i].nodeId);

                if (dead.Count == 0) return;

                nodes.RemoveAll(delegate (RunNodeData d) { return dead.Contains(d.nodeId); });
                for (int i = 0; i < nodes.Count; i++)
                    nodes[i].nextNodeIds.RemoveAll(delegate (string id) { return dead.Contains(id); });
            }
        }

        /// <summary>
        /// 讓每個節點都走得到終點。
        ///
        /// 【為什麼需要】BFS 保證「跳數 k 的節點有一個 k-1 的鄰居」，
        /// 但**不保證有 k+1 的鄰居** —— BFS 樹的葉子就沒有。
        /// 那種節點玩家走進去就出不來了。實測 200 張圖有 405 個。
        ///
        /// 【⚠️ 迴圈】舊版註解寫「只往走得到終點的節點連，所以不可能繞回來」—— **錯的。**
        /// 目標走得到終點，不代表它走不回自己：A→B（死路）而 A 本身也走得到終點，
        /// B 就會補一條 B→A，玩家從 A 進 B 又被送回 A。實測 300 張圖有 271 張有迴圈、
        /// 1141 條往回走的邊（2026-09-13 試玩回報「繞一圈回到原節點」）。
        ///
        /// 所以候選要多一個條件：**從目標出發走不回自己**（CanReach 檢查）。
        /// 優先往更深的層連，其次同層，最後才考慮更淺的 —— 三者都不會形成迴圈。
        ///
        /// 【為什麼只連三角化的鄰居】保住平面性。隨便連最近的就會交叉 ——
        /// 那正是上一版每張圖 3.5 處交叉的原因。
        /// </summary>
        private static void EnsureReachesGoal(
            List<RunNodeData> nodes, int[] layer, List<List<int>> adj, int maxHop)
        {
            var goal = new bool[nodes.Count];
            for (int i = 0; i < nodes.Count; i++) goal[i] = layer[i] == maxHop;
            EnsureReachesGoal(nodes, layer, adj, goal);
        }

        /// <summary>同上，但終點由 goal 指定（單一 Boss 用這一支）。</summary>
        private static void EnsureReachesGoal(
            List<RunNodeData> nodes, int[] layer, List<List<int>> adj, bool[] goal)
        {
            int n = nodes.Count;
            var reaches = new bool[n];

            for (int i = 0; i < n; i++) if (goal[i]) reaches[i] = true;

            // 由深往淺傳播：只要有一個出邊通到「能到終點」的，自己就能到
            bool changed = true;
            int guard = 0;
            while (changed && guard++ < 64)
            {
                changed = false;
                for (int i = 0; i < n; i++)
                {
                    if (reaches[i]) continue;
                    for (int k = 0; k < nodes[i].nextNodeIds.Count; k++)
                    {
                        int idx = IndexOfId(nodes, nodes[i].nextNodeIds[k]);
                        if (idx < 0 || !reaches[idx]) continue;
                        reaches[i] = true; changed = true; break;
                    }
                }
            }

            // 補邊：到不了的，往鄰居裡「能到終點且跳數最大」的那一個連
            changed = true;
            guard = 0;
            while (changed && guard++ < 64)
            {
                changed = false;
                for (int i = 0; i < n; i++)
                {
                    if (reaches[i]) continue;

                    int best = -1;
                    for (int k = 0; k < adj[i].Count; k++)
                    {
                        int nb = adj[i][k];
                        if (!reaches[nb]) continue;
                        if (best >= 0 && layer[nb] <= layer[best]) continue;

                        // 從 nb 走得回 i 的話，這條邊就是迴圈
                        if (CanReach(nodes, nb, i)) continue;
                        best = nb;
                    }

                    if (best < 0) continue;
                    if (!nodes[i].nextNodeIds.Contains(nodes[best].nodeId))
                        nodes[i].nextNodeIds.Add(nodes[best].nodeId);

                    reaches[i] = true;
                    changed = true;
                }
            }
        }

        /// <summary>
        /// 每個節點最多留 `keep` 條出邊，優先留短的。
        ///
        /// 【為什麼要剪】Delaunay 每個點平均有 6 個鄰居，過濾成「往前」之後
        /// 還有 2~3 條。全部畫出來是一張三角網，看起來像結構圖不像地圖上的路。
        ///
        /// 【為什麼優先留短的】短邊是「隔壁那一站」，長邊是「橫跨半張圖」。
        /// 留短的路網才像真的走出來的路。
        ///
        /// ⚠️ **不能剪掉目標的唯一入邊** —— 那個節點就變成永遠走不到了。
        /// </summary>
        private static void PruneLinks(List<RunNodeData> nodes, int keep)
        {
            if (keep < 1) return;

            // 先數每個節點有幾條入邊
            var inCount = new Dictionary<string, int>();
            for (int i = 0; i < nodes.Count; i++)
                for (int k = 0; k < nodes[i].nextNodeIds.Count; k++)
                {
                    string id = nodes[i].nextNodeIds[k];
                    inCount[id] = (inCount.ContainsKey(id) ? inCount[id] : 0) + 1;
                }

            for (int i = 0; i < nodes.Count; i++)
            {
                if (nodes[i].nextNodeIds.Count <= keep) continue;

                RunNodeData from = nodes[i];
                var ids = new List<string>(from.nextNodeIds);

                ids.Sort(delegate (string x, string y)
                {
                    return DistTo(nodes, from, x).CompareTo(DistTo(nodes, from, y));
                });

                for (int k = ids.Count - 1; k >= keep; k--)
                {
                    string id = ids[k];
                    if (inCount[id] <= 1) continue;      // 這是它唯一的入邊，不能剪

                    from.nextNodeIds.Remove(id);
                    inCount[id] = inCount[id] - 1;
                }
            }
        }

        private static float DistTo(List<RunNodeData> nodes, RunNodeData from, string id)
        {
            int idx = IndexOfId(nodes, id);
            if (idx < 0) return float.MaxValue;

            float dx = nodes[idx].xPercent - from.xPercent;
            float dy = nodes[idx].yPercent - from.yPercent;
            return dx * dx + dy * dy;
        }

        /// <summary>沿著出邊，從 from 走得到 to 嗎。</summary>
        private static bool CanReach(List<RunNodeData> nodes, int from, int to)
        {
            if (from == to) return true;

            var seen = new bool[nodes.Count];
            var stack = new Stack<int>();
            stack.Push(from);
            seen[from] = true;

            while (stack.Count > 0)
            {
                int cur = stack.Pop();
                List<string> next = nodes[cur].nextNodeIds;
                for (int k = 0; k < next.Count; k++)
                {
                    int idx = IndexOfId(nodes, next[k]);
                    if (idx < 0 || seen[idx]) continue;
                    if (idx == to) return true;
                    seen[idx] = true;
                    stack.Push(idx);
                }
            }
            return false;
        }

        private static int IndexOfId(List<RunNodeData> nodes, string id)
        {
            for (int i = 0; i < nodes.Count; i++) if (nodes[i].nodeId == id) return i;
            return -1;
        }

        /// <summary>
        /// 【SpanningTree】稀疏連法：每個節點只保證**一條**主幹出邊，其餘依機率加回。
        ///
        /// 【為什麼要有這一版】三角化把「跳數差 1」的邊全留，40 個節點會有 69 條線，
        /// 畫出來是一張三角網 —— 像結構圖不像地圖上的路。
        ///
        /// 【為什麼先前的「事後剪枝」行不通】剪枝要保護「別人唯一的入邊」，
        /// 而大多數節點本來就只有一條入邊，於是幾乎剪不動（實測 68 → 69，等於沒剪）。
        /// **順序要反過來**：先只連必要的，再依機率加回 —— 這一版就是那個順序。
        ///
        /// 三步，缺一不可：
        ///   ① 主幹：每個非終點節點挑一條「跳數 +1 且最近」的出邊 → 不會有死路
        ///   ② 補入邊：沒有人連進來的節點，從跳數 -1 的最近鄰居拉一條 → 不會走不到
        ///   ③ 額外：其餘的邊依 extraLinkChance 加回 → 這才是「選擇」
        ///
        /// 三步都只用 Delaunay 的邊，所以平面性完整保留、連線不會交叉。
        /// </summary>
        private static void LinkSpanningTree(
            List<RunNodeData> nodes, List<Vector2> pts, int[] layer, List<List<int>> adj,
            int maxHop, MapGenerationSettings s, System.Random rng)
        {
            int n = nodes.Count;

            // ── ① 主幹 ──
            for (int i = 0; i < n; i++)
            {
                if (layer[i] >= maxHop) continue;

                int best = NearestNeighbourAtLayer(pts, adj, layer, i, layer[i] + 1);

                // 沒有 +1 的鄰居（BFS 樹的葉子）→ 挑跳數最大的那個鄰居
                if (best < 0)
                    for (int k = 0; k < adj[i].Count; k++)
                    {
                        int nb = adj[i][k];
                        if (layer[nb] <= layer[i]) continue;
                        if (best < 0 || layer[nb] > layer[best]) best = nb;
                    }

                if (best >= 0) nodes[i].nextNodeIds.Add(nodes[best].nodeId);
            }

            // ── ② 補入邊 ──
            var hasIn = new bool[n];
            for (int i = 0; i < n; i++)
                for (int k = 0; k < nodes[i].nextNodeIds.Count; k++)
                {
                    int idx = IndexOfId(nodes, nodes[i].nextNodeIds[k]);
                    if (idx >= 0) hasIn[idx] = true;
                }

            for (int i = 0; i < n; i++)
            {
                if (layer[i] == 0 || hasIn[i]) continue;

                int from = NearestNeighbourAtLayer(pts, adj, layer, i, layer[i] - 1);
                if (from < 0) continue;

                if (!nodes[from].nextNodeIds.Contains(nodes[i].nodeId))
                {
                    nodes[from].nextNodeIds.Add(nodes[i].nodeId);
                    hasIn[i] = true;
                }
            }

            // ── ③ 額外的岔路 ──
            if (s.extraLinkChance <= 0f) return;

            for (int i = 0; i < n; i++)
            {
                if (nodes[i].nextNodeIds.Count >= s.maxForwardLinks) continue;

                for (int k = 0; k < adj[i].Count; k++)
                {
                    int nb = adj[i][k];
                    if (layer[nb] - layer[i] != 1) continue;
                    if (nodes[i].nextNodeIds.Contains(nodes[nb].nodeId)) continue;
                    if (rng.NextDouble() > s.extraLinkChance) continue;

                    nodes[i].nextNodeIds.Add(nodes[nb].nodeId);
                    if (nodes[i].nextNodeIds.Count >= s.maxForwardLinks) break;
                }
            }
        }

        /// <summary>
        /// 【Lanes】幾條互不相交的路線，每隔幾層才有岔路相通。2026-11-27 討論：
        /// 「疏散地圖節點，明確路線，隔三四個節點才有交在一起的路徑」。
        ///
        /// ────────────────────────────────────────────────────────
        /// 【為什麼不是在 SpanningTree 上限制匯流】試過：限制「非匯流層不准兩條路進同一站」之後，
        /// 200 張圖平均匯流點只從 19 降到 18 —— 匯流主要來自三角網本身（下一層的點比這一層少，
        /// 一定有人得擠進同一站），不是連法挑的。要路線分明，得**先決定路線、再決定留哪些點**。
        ///
        /// 【怎麼找路線】一條一條找從起點到首領的路，每條都挑「跟已有路線共用最少節點」的那一條；
        /// 只有地形窄到沒得選才會共用（那一站就是交會點）。只走「跳數 +1」的三角化邊，所以每條路一樣長、而且連線不會交叉（三角化是平面圖）。
        /// 不在任何一條路上的點全部不要 —— 節點自然疏散。
        ///
        /// 【岔路】只在第 mergeEveryLayers、2×mergeEveryLayers… 層，左右相鄰的兩條路之間
        /// 依 laneCrossChance 拉一條（也只用三角化的邊）。
        ///
        /// 找不到至少兩條路（地形太窄）就回傳 false，由呼叫端退回 SpanningTree。
        /// </summary>
        private static bool LinkLanes(
            List<RunNodeData> nodes, List<Vector2> pts, int[] layer, List<List<int>> adj,
            int maxHop, MapGenerationSettings s, System.Random rng, int boss)
        {
            int n = nodes.Count;
            int start = -1;
            for (int i = 0; i < n; i++) if (layer[i] == 0) { start = i; break; }
            if (boss < 0)
                for (int i = 0; i < n; i++) if (layer[i] == maxHop) { boss = i; break; }
            if (start < 0 || boss < 0 || maxHop < 2) return false;

            int want = Mathf.Max(2, s.laneCount);

            // 依層排好，DP 只往 +1 層走
            var order = new List<int>();
            for (int i = 0; i < n; i++) if (layer[i] >= 0 && layer[i] <= layer[boss]) order.Add(i);
            order.Sort((x, y) => layer[x].CompareTo(layer[y]));

            // ── 一條一條找：每條都挑「跟已經有的路線共用最少節點」的那一條 ──
            // 共用一個點的代價遠大於繞遠路，所以只有地形窄到沒得選（瓶頸）才會共用 ——
            // 那一站自然就是路線交會的地方。最大流版只接受完全不相交的路，
            // 但起點常在角落、只有一個出口，實測多半湊不到兩條，只好退回舊連法。
            const float ShareCost = 1000f;
            var useCount = new int[n];
            var lanes = new List<List<int>>();
            var cost = new float[n];
            var prev = new int[n];

            for (int f = 0; f < want; f++)
            {
                for (int i = 0; i < n; i++) { cost[i] = float.MaxValue; prev[i] = -1; }
                cost[start] = 0f;

                for (int oi = 0; oi < order.Count; oi++)
                {
                    int u = order[oi];
                    if (cost[u] == float.MaxValue) continue;
                    for (int k = 0; k < adj[u].Count; k++)
                    {
                        int v = adj[u][k];
                        if (layer[v] != layer[u] + 1 || layer[v] > layer[boss]) continue;

                        float c = cost[u] + (pts[v] - pts[u]).magnitude * 0.01f + (float)rng.NextDouble() * 0.05f;
                        if (v != boss && useCount[v] > 0) c += ShareCost * useCount[v];
                        if (c >= cost[v]) continue;
                        cost[v] = c;
                        prev[v] = u;
                    }
                }
                if (prev[boss] < 0) break;

                var lane = new List<int>();
                for (int v = boss; v >= 0; v = v == start ? -1 : prev[v]) lane.Add(v);
                lane.Reverse();

                // 新走到的站不到兩個 —— 這條等於沒有新路線，不要了
                // （地形窄的圖第二條路常常大半跟第一條共用，只在中間繞開一段 —— 那也算一條岔路，留著）
                int fresh = 0;
                for (int k = 1; k + 1 < lane.Count; k++) if (useCount[lane[k]] == 0) fresh++;
                if (lanes.Count > 0 && fresh < 2) break;

                for (int k = 0; k < lane.Count; k++) useCount[lane[k]]++;
                lanes.Add(lane);
            }
            if (lanes.Count < 2) return false;

            // 由左到右排好 —— 「隔壁的路線」才有意義（用整條路的平均 x：開頭可能共用同一站）
            System.Func<List<int>, float> meanX = l => { float t = 0f; for (int k = 0; k < l.Count; k++) t += pts[l[k]].x; return t / l.Count; };
            lanes.Sort((x, y) => meanX(x).CompareTo(meanX(y)));

            // ── 連線 ──
            for (int i = 0; i < n; i++) nodes[i].nextNodeIds.Clear();
            foreach (var lane in lanes)
                for (int k = 0; k + 1 < lane.Count; k++)
                    if (!nodes[lane[k]].nextNodeIds.Contains(nodes[lane[k + 1]].nodeId))
                        nodes[lane[k]].nextNodeIds.Add(nodes[lane[k + 1]].nodeId);

            int every = s.mergeEveryLayers;
            if (every > 0 && s.laneCrossChance > 0f)
            {
                for (int l = every; l + 1 < layer[boss]; l += every)
                {
                    for (int a = 0; a + 1 < lanes.Count; a++)
                    {
                        // 左右兩條各試一個方向，**一層最多一條** —— 岔路稀少才看得出是岔路
                        // lane[l] 就是那條路在第 l 層的點（每一步剛好 +1 層）
                        int la = lanes[a][l], lb = lanes[a + 1][l];
                        int na = lanes[a][l + 1], nb = lanes[a + 1][l + 1];
                        bool flip = rng.NextDouble() < 0.5;
                        int from = flip ? lb : la, to = flip ? na : nb;
                        if (!adj[from].Contains(to)) { from = flip ? la : lb; to = flip ? nb : na; }
                        if (!adj[from].Contains(to)) continue;
                        if (rng.NextDouble() > s.laneCrossChance) continue;
                        if (!nodes[from].nextNodeIds.Contains(nodes[to].nodeId))
                            nodes[from].nextNodeIds.Add(nodes[to].nodeId);
                    }
                }
            }

            nodes[boss].kind = MapNodeKind.Boss;
            for (int i = 0; i < n; i++)
                if (i != boss && nodes[i].kind == MapNodeKind.Boss)
                    nodes[i].kind = PickKind(s, rng, maxHop - 1, maxHop + 1);
            return true;
        }

        /// <summary>adj[from] 裡跳數剛好是 wantLayer 的鄰居中，距離最近的那一個。</summary>
        private static int NearestNeighbourAtLayer(
            List<Vector2> pts, List<List<int>> adj, int[] layer, int from, int wantLayer)
        {
            int best = -1; float bd = float.MaxValue;
            for (int k = 0; k < adj[from].Count; k++)
            {
                int nb = adj[from][k];
                if (layer[nb] != wantLayer) continue;

                float d = (pts[nb] - pts[from]).sqrMagnitude;
                if (d >= bd) continue;
                bd = d; best = nb;
            }
            return best;
        }

        private static void HopLink(
            List<RunNodeData> nodes, int[] layer, int a, int b, HashSet<long> seen)
        {
            int lo = layer[a] <= layer[b] ? a : b;
            int hi = lo == a ? b : a;

            if (layer[hi] - layer[lo] != 1) return;   // 同層或跳太多都不是「下一站」

            long key = (long)lo * 100000 + hi;
            if (!seen.Add(key)) return;

            nodes[lo].nextNodeIds.Add(nodes[hi].nodeId);
        }
    }
}
