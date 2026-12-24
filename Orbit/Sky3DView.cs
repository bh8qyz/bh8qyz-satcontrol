using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using OpenTK.Graphics.OpenGL;
using OpenTK.Mathematics;

namespace SatControl.Orbit
{
    /// <summary>
    /// 3D 追星视图：站在云台后方观察天线指向与卫星过境轨迹。
    /// 坐标系为站心东北天（ENU）：x 东、y 北、z 上；方位角北=0 顺时针，仰角 -90~90。
    /// 固定管线渲染（兼容 profile），兼容老显卡；鼠标左键拖拽旋转，滚轮缩放。
    /// </summary>
    public class Sky3DView : OpenTK.GLControl.GLControl
    {
        // ---- 实时数据（由主窗体每帧推送） ----
        private double _satAz, _satEl;
        private double _antAz, _antEl;
        private double _homeAz, _homeEl;
        private readonly List<(double Az, double El)> _history = new List<(double, double)>();
        private readonly List<(double Az, double El)> _passTrack = new List<(double, double)>();

        // ---- 场景半径（留出边距，整体收在控件区域内） ----
        private const float SkyR = 3.2f;    // 天球网格半径
        private const float TrackR = 2.8f; // 轨迹 / 卫星 / 归位半径

        // ---- 相机（球坐标，绕场景中心） ----
        private float _camYaw = 180.0f;    // 绕垂直轴；180° 站在南侧朝北看，画面上北下南
        private float _camPitch = 17.0f;    // 俯视角：地平椭圆展开，高纬圈与天顶不挤在顶部
        private float _camDist = 6.6f;      // 相机距离：天盖铺满控件且高纬圈不溢出顶部
        private bool _dragging;
        private Point _lastMouse;

        private bool _glReady;
        private float[] _mv, _proj;   // 从 GL 内部读回的生效矩阵（列主序），用于反投影
        private readonly System.Windows.Forms.Timer _renderTimer;

        /// <summary>每帧渲染后触发，通知上层按最新锚点刷新平级角度标签</summary>
        public event Action LabelsAnchorChanged;

        private static OpenTK.GLControl.GLControlSettings MakeSettings()
        {
            // 固定管线（glBegin/glVertex）需要兼容 profile；Core profile 会禁用立即模式
            return new OpenTK.GLControl.GLControlSettings
            {
                API = OpenTK.Windowing.Common.ContextAPI.OpenGL,
                Profile = OpenTK.Windowing.Common.ContextProfile.Compatability
            };
        }

        public Sky3DView() : base(MakeSettings())
        {
            BackColor = Color.FromArgb(16, 32, 52);
            Load += (s, e) => InitGL();
            Resize += (s, e) => OnResizeGL();
            // GLControl 不保证冒泡 Paint 事件，用定时器在 UI 线程主动渲染
            _renderTimer = new System.Windows.Forms.Timer { Interval = 50 };
            _renderTimer.Tick += (s, e) => Render();
            _renderTimer.Start();
            MouseDown += (s, e) => { _dragging = true; _lastMouse = e.Location; Capture = true; };
            MouseUp += (s, e) => { _dragging = false; Capture = false; };
            MouseMove += (s, e) =>
            {
                if (!_dragging) return;
                float dx = e.X - _lastMouse.X, dy = e.Y - _lastMouse.Y;
                _lastMouse = e.Location;
                _camYaw += dx * 0.4f;
                _camPitch = MathHelper.Clamp(_camPitch + dy * 0.4f, -20f, 80f);
                Invalidate();
            };
            MouseWheel += (s, e) =>
            {
                _camDist = MathHelper.Clamp(_camDist - e.Delta / 120f * 0.8f, 4.5f, 16f);
                Invalidate();
            };
        }

        // ---------- 数据推送 ----------
        public void SetSatellite(double az, double el) { _satAz = az; _satEl = el; Invalidate(); }
        public void SetAntenna(double az, double el) { _antAz = az; _antEl = el; Invalidate(); }
        public void SetHome(double az, double el) { _homeAz = az; _homeEl = el; Invalidate(); }

        public void SetHistory(List<(double Az, double El)> pts)
        {
            _history.Clear();
            if (pts != null) _history.AddRange(pts);
            Invalidate();
        }

        public void SetPassTrack(List<(double Az, double El)> pts)
        {
            _passTrack.Clear();
            if (pts != null) _passTrack.AddRange(pts);
            Invalidate();
        }

        private void InitGL()
        {
            GL.Enable(EnableCap.DepthTest);
            GL.ClearColor(16f / 255f, 32f / 255f, 52f / 255f, 1f);
            _glReady = true;
            OnResizeGL();
        }

        private void OnResizeGL()
        {
            if (!_glReady || ClientSize.Width <= 0) return;
            MakeCurrent();
            GL.Viewport(0, 0, ClientSize.Width, ClientSize.Height);
        }

        // ---------- 坐标换算：az/el -> ENU 三维单位方向向量 ----------
        private static Vector3 Dir(double azDeg, double elDeg, double radius)
        {
            double az = azDeg * Math.PI / 180.0;
            double el = elDeg * Math.PI / 180.0;
            double ce = Math.Cos(el);
            return new Vector3(
                (float)(ce * Math.Sin(az) * radius),   // x 东
                (float)(ce * Math.Cos(az) * radius),   // y 北
                (float)(Math.Sin(el) * radius));         // z 上
        }

        private static void V(Vector3 p) { GL.Vertex3(p.X, p.Y, p.Z); }

        // ---------- 3D 点反投影到控件屏幕坐标 ----------
        private PointF? Project(Vector3 p)
        {
            if (ClientSize.Width <= 0 || ClientSize.Height <= 0) return null;
            if (_mv == null || _proj == null) return null;
            // 用 GL 内部读回的列主序矩阵做列向量变换，避开 OpenTK 行主序乘法约定
            Vector4 v = MatVec(_mv, new Vector4(p, 1f));
            Vector4 clip = MatVec(_proj, v);
            if (clip.W <= 0.01f) return null;
            float nx = clip.X / clip.W;
            float ny = clip.Y / clip.W;
            float nz = clip.Z / clip.W;
            if (nz < -1f || nz > 1f) return null;
            float x = (nx * 0.5f + 0.5f) * ClientSize.Width;
            float y = (0.5f - ny * 0.5f) * ClientSize.Height;
            return new PointF(x, y);
        }

        // 列主序矩阵 × 列向量（GL glGet 读回布局 m[col*4+row]）
        private static Vector4 MatVec(float[] m, Vector4 v)
        {
            return new Vector4(
                m[0] * v.X + m[4] * v.Y + m[8] * v.Z + m[12] * v.W,
                m[1] * v.X + m[5] * v.Y + m[9] * v.Z + m[13] * v.W,
                m[2] * v.X + m[6] * v.Y + m[10] * v.Z + m[14] * v.W,
                m[3] * v.X + m[7] * v.Y + m[11] * v.Z + m[15] * v.W);
        }

        // ---------- 角度标注锚点：反投影到控件屏幕坐标，供上层平级 Label 定位 ----------
        public List<(string Text, float X, float Y, bool Visible)> GetLabelAnchors()
        {
            var result = new List<(string, float, float, bool)>();
            if (ClientSize.Width <= 0) return result;

            // 方位角：四正向用地名，其余经线标度数（北 0°、东 90°、南 180°、西 270°）
            var azDefs = new (double Az, string Text)[]
            {
                (0, "北"), (30, "30°"), (60, "60°"), (90, "东"),
                (120, "120°"), (150, "150°"), (180, "南"), (210, "210°"),
                (240, "240°"), (270, "西"), (300, "300°"), (330, "330°")
            };
            foreach (var l in azDefs)
            {
                var p = Project(Dir(l.Az, 0, SkyR));
                if (p.HasValue)
                {
                    float px = p.Value.X, py = p.Value.Y;
                    if (Math.Abs(l.Az - 180) < 1) py -= 16f; // 南侧标签上抬，避开底部归位状态条
                    result.Add((l.Text, px, py, true));
                }
                else
                {
                    result.Add((l.Text, 0f, 0f, false));
                }
            }
            // 仰角纬线：30°、60°（标在东侧射线旁，加 EL 前缀与方位角区分，避开南北方位标签）
            var elDefs = new (int El, string Text)[] { (30, "EL 30°"), (60, "EL 60°") };
            foreach (var l in elDefs)
            {
                var p = Project(Dir(90, l.El, SkyR));
                if (p.HasValue)
                {
                    result.Add((l.Text, p.Value.X - 12, p.Value.Y, true));
                }
                else
                {
                    result.Add((l.Text, 0f, 0f, false));
                }
            }
            // 天顶（仰角 90°）独立标注，与 60° 纬圈明确区分
            var zen = Project(Dir(0, 90, SkyR));
            if (zen.HasValue)
                result.Add(("天顶", zen.Value.X, zen.Value.Y - 6, true));
            else
                result.Add(("天顶", 0f, 0f, false));
            return result;
        }

        private void Render()
        {
            if (!_glReady) return;
            try
            {
                MakeCurrent();
                GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);

                // 投影
                GL.MatrixMode(MatrixMode.Projection);
                GL.LoadIdentity();
                float aspect = (float)ClientSize.Width / Math.Max(1, ClientSize.Height);
                Matrix4 persp = Matrix4.CreatePerspectiveFieldOfView(
                    MathHelper.DegreesToRadians(50f), aspect, 0.1f, 100f);
                GL.LoadMatrix(ref persp);
                _proj = new float[16];
                GL.GetFloat(GetPName.ProjectionMatrix, _proj);

                // 模型视图：相机绕天球中心 (0,0,0) 球坐标
                GL.MatrixMode(MatrixMode.Modelview);
                GL.LoadIdentity();
                Vector3 target = new Vector3(0, 0, 0.75f);
                float cy = _camYaw * MathHelper.Pi / 180f;
                float cp = _camPitch * MathHelper.Pi / 180f;
                Vector3 eye = target + new Vector3(
                    (float)(Math.Cos(cp) * Math.Sin(cy)),
                    (float)(Math.Cos(cp) * Math.Cos(cy)),
                    (float)Math.Sin(cp)) * _camDist;
                Matrix4 view = Matrix4.LookAt(eye, target, Vector3.UnitZ);
                GL.LoadMatrix(ref view);
                _mv = new float[16];
                GL.GetFloat(GetPName.ModelviewMatrix, _mv);

                DrawGroundAndGrid();
                DrawPassTrack();
                DrawHistoryTrack();
                DrawHomeMarker();
                DrawAntenna();
                DrawIss();

                SwapBuffers();
                LabelsAnchorChanged?.Invoke();
            }
            catch { /* 渲染异常不打断定时刷新 */ }
        }

        // ---------- 地面 + 地平线 + 天空网格 ----------
        private void DrawGroundAndGrid()
        {
            // 地平圈
            GL.Color4(0.80f, 0.90f, 1.0f, 1f);
            GL.Begin(PrimitiveType.LineLoop);
            for (int i = 0; i < 64; i++)
            {
                double az = i * 360.0 / 64.0;
                V(Dir(az, 0, SkyR));
            }
            GL.End();

            // 方位射线（每 30°）+ 仰角环（30°/60°）
            GL.Color4(0.72f, 0.84f, 0.98f, 1f);
            for (int az = 0; az < 360; az += 30)
            {
                GL.Begin(PrimitiveType.LineStrip);
                for (int el = 0; el <= 90; el += 15)
                {
                    V(Dir(az, el, SkyR));
                }
                GL.End();
            }
            foreach (var el in new[] { 30, 60 })
            {
                GL.Begin(PrimitiveType.LineLoop);
                for (int i = 0; i < 64; i++)
                {
                    double az = i * 360.0 / 64.0;
                    V(Dir(az, el, SkyR));
                }
                GL.End();
            }
        }

        // ---------- 本次过境预报弧（亮色突出） ----------
        private void DrawPassTrack()
        {
            DrawTrack(_passTrack, 1.0f, 0.85f, 0.2f, 1f, 2f);
        }

        // ---------- 已飞历史弧（暗色） ----------
        private void DrawHistoryTrack()
        {
            DrawTrack(_history, 0.6f, 0.6f, 0.65f, 0.8f, 1f);
        }

        /// <summary>画轨迹：跳过地平线下点；方位跨 360/0 跳变处断开，避免连线穿过球面。</summary>
        private void DrawTrack(List<(double Az, double El)> pts, float r, float g, float b, float a, float width)
        {
            if (pts == null || pts.Count < 2) return;
            GL.Color4(r, g, b, a);
            GL.LineWidth(width);
            bool pen = false;
            double prevAz = double.NaN;
            for (int i = 0; i < pts.Count; i++)
            {
                var t = pts[i];
                if (t.El < -1) continue; // 地平线下不绘制
                bool jump = !double.IsNaN(prevAz) && AzJump(prevAz, t.Az);
                if (!pen || jump)
                {
                    if (pen) GL.End();
                    GL.Begin(PrimitiveType.LineStrip);
                    pen = true;
                }
                V(Dir(t.Az, t.El, TrackR));
                prevAz = t.Az;
            }
            if (pen) GL.End();
            GL.LineWidth(1f);
        }

        private static bool AzJump(double a, double b)
        {
            // 相邻点原始方位差 >180° 视为跨越 0°/360° 边界，需断开连线
            return Math.Abs(a - b) > 180;
        }

        private static double Norm360(double az)
        {
            var x = az % 360.0;
            return x < 0 ? x + 360 : x;
        }

        // ---------- 归位点标记（青色） ----------
        private void DrawHomeMarker()
        {
            Vector3 p = Dir(_homeAz, _homeEl, TrackR);
            GL.Color4(0f, 1f, 1f, 1f);
            GL.PointSize(8f);
            GL.Begin(PrimitiveType.Points);
            V(p);
            GL.End();
        }

        // ---------- 5 单元八木天线 ----------
        private void DrawAntenna()
        {
            // 天线方向（ENU），主梁沿此方向；杆顶抬高
            Vector3 dir = Vector3.Normalize(Dir(_antAz, _antEl, 1.0f));
            Vector3 baseP = new Vector3(0, 0, 0.15f);

            // 垂直立杆（地面到杆顶）
            GL.Color4(0.7f, 0.7f, 0.75f, 1f);
            GL.Begin(PrimitiveType.Lines);
            GL.Vertex3(0, 0, 0);
            V(baseP);
            GL.End();

            // 主梁长度与振子横向单位（与主梁、天顶垂直）
            float boomLen = 1.6f;
            Vector3 up = Vector3.UnitZ;
            Vector3 cross = Vector3.Normalize(Vector3.Cross(dir, up));
            if (cross.Length < 0.01f) cross = Vector3.UnitX;

            // 主梁
            GL.Color4(0.55f, 0.85f, 0.55f, 1f);
            GL.Begin(PrimitiveType.Lines);
            V(baseP);
            V(baseP + dir * boomLen);
            GL.End();

            // 5 单元：反射器 t=0.08（最长）、有源 t=0.38、导向器 t=0.62/0.8/0.95（渐短）
            double[,] elements =
            {
                { 0.08, 0.30 },
                { 0.38, 0.26 },
                { 0.62, 0.22 },
                { 0.80, 0.19 },
                { 0.95, 0.16 },
            };
            GL.Color4(0.85f, 1f, 0.85f, 1f);
            GL.Begin(PrimitiveType.Lines);
            for (int i = 0; i < elements.GetLength(0); i++)
            {
                double t = elements[i, 0];
                float half = (float)elements[i, 1];
                Vector3 c = baseP + dir * boomLen * (float)t;
                V(c - cross * half);
                V(c + cross * half);
            }
            GL.End();
        }

        // ---------- 3D 国际空间站（简化：主体 + 双侧太阳能板 + 小天线） ----------
        private void DrawIss()
        {
            Vector3 pos = Dir(_satAz, _satEl, TrackR);
            if (_satEl < -1) return; // 地平线下不绘制

            GL.PushMatrix();
            GL.Translate(pos);

            // 主体（圆角长方体简化为白色盒体）
            GL.Color4(0.92f, 0.92f, 0.9f, 1f);
            DrawBox(0.26f, 0.14f, 0.14f);

            // 左右太阳能板（深蓝矩形，沿 y 展开）
            GL.Color4(0.25f, 0.45f, 0.85f, 1f);
            DrawPanel(0.42f, 0.14f, 0.014f);
            DrawPanel(-0.42f, 0.14f, 0.014f);

            // 顶部小天线
            GL.Color4(0.9f, 0.9f, 0.9f, 1f);
            GL.Begin(PrimitiveType.Lines);
            GL.Vertex3(0, 0, 0.07f);
            GL.Vertex3(0, 0, 0.20f);
            GL.End();

            GL.PopMatrix();
        }

        private void DrawBox(float sx, float sy, float sz)
        {
            float x = sx / 2, y = sy / 2, z = sz / 2;
            GL.Begin(PrimitiveType.Quads);
            // 顶面
            V(new Vector3(-x, -y, z)); V(new Vector3(x, -y, z));
            V(new Vector3(x, y, z)); V(new Vector3(-x, y, z));
            // 底面
            V(new Vector3(-x, -y, -z)); V(new Vector3(-x, y, -z));
            V(new Vector3(x, y, -z)); V(new Vector3(x, -y, -z));
            // 北面（+y）
            V(new Vector3(-x, y, -z)); V(new Vector3(-x, y, z));
            V(new Vector3(x, y, z)); V(new Vector3(x, y, -z));
            // 南面（-y）
            V(new Vector3(-x, -y, -z)); V(new Vector3(x, -y, -z));
            V(new Vector3(x, -y, z)); V(new Vector3(-x, -y, z));
            // 东面（+x）
            V(new Vector3(x, -y, -z)); V(new Vector3(x, y, -z));
            V(new Vector3(x, y, z)); V(new Vector3(x, -y, z));
            // 西面（-x）
            V(new Vector3(-x, -y, -z)); V(new Vector3(-x, -y, z));
            V(new Vector3(-x, y, z)); V(new Vector3(-x, y, -z));
            GL.End();
        }

        private void DrawPanel(float cy, float h, float t)
        {
            float w = 0.30f;
            GL.Begin(PrimitiveType.Quads);
            V(new Vector3(-w / 2, cy - h / 2, t));
            V(new Vector3(w / 2, cy - h / 2, t));
            V(new Vector3(w / 2, cy + h / 2, t));
            V(new Vector3(-w / 2, cy + h / 2, t));
            GL.End();
        }
    }
}
