using System;
using System.Drawing;
using System.Windows.Forms;
using OpenTK.Graphics.OpenGL;
using OpenTK.Mathematics;

namespace SatControl.Orbit
{
    /// <summary>展示模型种类：长征运载火箭 / 天宫空间站。</summary>
    public enum ModelKind { Rocket, Station }

    /// <summary>
    /// 程序化三维模型视图：固定管线渲染，鼠标左键拖拽旋转，滚轮缩放。
    /// 空间站按公开 T 字构型近似（核心舱 / 问天 / 梦天 / 神舟 / 天舟 / 太阳翼）。
    /// </summary>
    public class Model3DView : OpenTK.GLControl.GLControl
    {
        private readonly ModelKind _kind;

        // ---- 相机（球坐标，绕场景中心） ----
        private float _yaw, _pitch, _dist;
        private bool _dragging;
        private Point _lastMouse;
        private bool _glReady;
        private int _frame;
        private readonly System.Windows.Forms.Timer _renderTimer;

        private static readonly Vector3 Light = Vector3.Normalize(new Vector3(-0.55f, 0.75f, 0.55f));

        private static OpenTK.GLControl.GLControlSettings MakeSettings()
        {
            return new OpenTK.GLControl.GLControlSettings
            {
                API = OpenTK.Windowing.Common.ContextAPI.OpenGL,
                Profile = OpenTK.Windowing.Common.ContextProfile.Compatability
            };
        }

        public Model3DView(ModelKind kind) : base(MakeSettings())
        {
            _kind = kind;
            BackColor = Color.FromArgb(16, 32, 52);

            if (kind == ModelKind.Rocket)
            {
                _yaw = 15f; _pitch = 8f; _dist = 6.8f;
            }
            else
            {
                _yaw = 28f; _pitch = 24f; _dist = 9.4f;
            }

            Load += (s, e) => InitGL();
            Resize += (s, e) => OnResizeGL();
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
                _yaw += dx * 0.45f;
                _pitch = MathHelper.Clamp(_pitch + dy * 0.45f, -70f, 80f);
                Invalidate();
            };
            MouseWheel += (s, e) =>
            {
                _dist = MathHelper.Clamp(_dist - e.Delta / 120f * 0.7f, 3.0f, 14f);
                Invalidate();
            };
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

        private void Render()
        {
            if (!_glReady) return;
            try
            {
                MakeCurrent();
                _frame++;
                GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);

                GL.MatrixMode(MatrixMode.Projection);
                GL.LoadIdentity();
                float aspect = (float)ClientSize.Width / Math.Max(1, ClientSize.Height);
                Matrix4 persp = Matrix4.CreatePerspectiveFieldOfView(
                    MathHelper.DegreesToRadians(50f), aspect, 0.1f, 100f);
                GL.LoadMatrix(ref persp);

                GL.MatrixMode(MatrixMode.Modelview);
                GL.LoadIdentity();
                Vector3 target = Vector3.Zero;
                float cy = _yaw * MathHelper.Pi / 180f;
                float cp = _pitch * MathHelper.Pi / 180f;
                Vector3 eye = target + new Vector3(
                    (float)(Math.Cos(cp) * Math.Sin(cy)),
                    (float)(Math.Sin(cp)),
                    (float)(Math.Cos(cp) * Math.Cos(cy))) * _dist;
                Matrix4 view = Matrix4.LookAt(eye, target, Vector3.UnitY);
                GL.LoadMatrix(ref view);

                GL.PushMatrix();
                if (_kind == ModelKind.Rocket) DrawRocket();
                else DrawStation();
                GL.PopMatrix();

                SwapBuffers();
            }
            catch { /* 渲染异常不打断定时刷新 */ }
        }

        // ================= 颜色 =================

        private static readonly Vector3 Hull = new Vector3(0.93f, 0.92f, 0.89f);
        private static readonly Vector3 HullLight = new Vector3(0.96f, 0.96f, 0.94f);
        private static readonly Vector3 Ring = new Vector3(0.73f, 0.75f, 0.78f);
        private static readonly Vector3 DockMetal = new Vector3(0.56f, 0.59f, 0.63f);
        private static readonly Vector3 DockDark = new Vector3(0.17f, 0.19f, 0.22f);
        private static readonly Vector3 PanelBlue = new Vector3(0.12f, 0.24f, 0.48f);
        private static readonly Vector3 PanelGrid = new Vector3(0.59f, 0.71f, 0.90f);
        private static readonly Vector3 Radiator = new Vector3(0.96f, 0.96f, 0.97f);
        private static readonly Vector3 Antenna = new Vector3(0.91f, 0.92f, 0.93f);
        private static readonly Vector3 Reentry = new Vector3(0.18f, 0.20f, 0.22f);
        private static readonly Vector3 Thruster = new Vector3(0.29f, 0.31f, 0.34f);

        private static readonly Vector3 RWhite = new Vector3(0.90f, 0.90f, 0.88f);
        private static readonly Vector3 RIvory = new Vector3(0.95f, 0.95f, 0.93f);
        private static readonly Vector3 RRed = new Vector3(0.72f, 0.16f, 0.16f);
        private static readonly Vector3 RDark = new Vector3(0.28f, 0.30f, 0.34f);
        private static readonly Vector3 RNozzle = new Vector3(0.16f, 0.16f, 0.18f);

        // ================= 程序化几何体 =================

        private static Vector3 Shade(Vector3 col, float bright)
        {
            return new Vector3(
                Math.Min(1f, col.X * bright),
                Math.Min(1f, col.Y * bright),
                Math.Min(1f, col.Z * bright));
        }

        private void CylinderY(float r, float y0, float y1, int seg, Vector3 col, bool caps = true)
        {
            for (int i = 0; i < seg; i++)
            {
                double a0 = 2 * Math.PI * i / seg, a1 = 2 * Math.PI * (i + 1) / seg;
                double am = (a0 + a1) / 2;
                Vector3 n = new Vector3((float)Math.Cos(am), 0, (float)Math.Sin(am));
                float b = 0.55f + 0.45f * Math.Max(0f, Vector3.Dot(n, Light));
                Vector3 c = Shade(col, b);
                GL.Color4(c.X, c.Y, c.Z, 1f);
                GL.Begin(PrimitiveType.Quads);
                GL.Vertex3((float)(r * Math.Cos(a0)), y0, (float)(r * Math.Sin(a0)));
                GL.Vertex3((float)(r * Math.Cos(a1)), y0, (float)(r * Math.Sin(a1)));
                GL.Vertex3((float)(r * Math.Cos(a1)), y1, (float)(r * Math.Sin(a1)));
                GL.Vertex3((float)(r * Math.Cos(a0)), y1, (float)(r * Math.Sin(a0)));
                GL.End();
            }
            if (!caps) return;
            Vector3 top = Shade(col, 0.85f), bot = Shade(col, 0.5f);
            GL.Begin(PrimitiveType.TriangleFan);
            GL.Color4(top.X, top.Y, top.Z, 1f); GL.Vertex3(0, y1, 0);
            for (int i = 0; i <= seg; i++) { double a = 2 * Math.PI * i / seg; GL.Vertex3((float)(r * Math.Cos(a)), y1, (float)(r * Math.Sin(a))); }
            GL.End();
            GL.Begin(PrimitiveType.TriangleFan);
            GL.Color4(bot.X, bot.Y, bot.Z, 1f); GL.Vertex3(0, y0, 0);
            for (int i = seg; i >= 0; i--) { double a = 2 * Math.PI * i / seg; GL.Vertex3((float)(r * Math.Cos(a)), y0, (float)(r * Math.Sin(a))); }
            GL.End();
        }

        private void CylinderX(float rPlus, float rMinus, float len, int seg, Vector3 col, bool caps = true)
        {
            float x0 = -len / 2, x1 = len / 2;
            for (int i = 0; i < seg; i++)
            {
                double a0 = 2 * Math.PI * i / seg, a1 = 2 * Math.PI * (i + 1) / seg;
                double am = (a0 + a1) / 2;
                Vector3 n = new Vector3(0, (float)Math.Cos(am), (float)Math.Sin(am));
                float b = 0.55f + 0.45f * Math.Max(0f, Vector3.Dot(n, Light));
                Vector3 c = Shade(col, b);
                GL.Color4(c.X, c.Y, c.Z, 1f);
                GL.Begin(PrimitiveType.Quads);
                GL.Vertex3(x0, (float)(rMinus * Math.Cos(a0)), (float)(rMinus * Math.Sin(a0)));
                GL.Vertex3(x0, (float)(rMinus * Math.Cos(a1)), (float)(rMinus * Math.Sin(a1)));
                GL.Vertex3(x1, (float)(rPlus * Math.Cos(a1)), (float)(rPlus * Math.Sin(a1)));
                GL.Vertex3(x1, (float)(rPlus * Math.Cos(a0)), (float)(rPlus * Math.Sin(a0)));
                GL.End();
            }
            if (!caps) return;
            Vector3 p = Shade(col, 0.85f), m = Shade(col, 0.5f);
            GL.Begin(PrimitiveType.TriangleFan);
            GL.Color4(p.X, p.Y, p.Z, 1f); GL.Vertex3(x1, 0, 0);
            for (int i = 0; i <= seg; i++) { double a = 2 * Math.PI * i / seg; GL.Vertex3(x1, (float)(rPlus * Math.Cos(a)), (float)(rPlus * Math.Sin(a))); }
            GL.End();
            GL.Begin(PrimitiveType.TriangleFan);
            GL.Color4(m.X, m.Y, m.Z, 1f); GL.Vertex3(x0, 0, 0);
            for (int i = seg; i >= 0; i--) { double a = 2 * Math.PI * i / seg; GL.Vertex3(x0, (float)(rMinus * Math.Cos(a)), (float)(rMinus * Math.Sin(a))); }
            GL.End();
        }

        private void CylinderZ(float r, float len, int seg, Vector3 col, bool caps = true)
        {
            float z0 = -len / 2, z1 = len / 2;
            for (int i = 0; i < seg; i++)
            {
                double a0 = 2 * Math.PI * i / seg, a1 = 2 * Math.PI * (i + 1) / seg;
                double am = (a0 + a1) / 2;
                Vector3 n = new Vector3((float)Math.Cos(am), (float)Math.Sin(am), 0);
                float b = 0.55f + 0.45f * Math.Max(0f, Vector3.Dot(n, Light));
                Vector3 c = Shade(col, b);
                GL.Color4(c.X, c.Y, c.Z, 1f);
                GL.Begin(PrimitiveType.Quads);
                GL.Vertex3((float)(r * Math.Cos(a0)), (float)(r * Math.Sin(a0)), z0);
                GL.Vertex3((float)(r * Math.Cos(a1)), (float)(r * Math.Sin(a1)), z0);
                GL.Vertex3((float)(r * Math.Cos(a1)), (float)(r * Math.Sin(a1)), z1);
                GL.Vertex3((float)(r * Math.Cos(a0)), (float)(r * Math.Sin(a0)), z1);
                GL.End();
            }
            if (!caps) return;
            Vector3 t = Shade(col, 0.85f), bm = Shade(col, 0.5f);
            GL.Begin(PrimitiveType.TriangleFan);
            GL.Color4(t.X, t.Y, t.Z, 1f); GL.Vertex3(0, 0, z1);
            for (int i = 0; i <= seg; i++) { double a = 2 * Math.PI * i / seg; GL.Vertex3((float)(r * Math.Cos(a)), (float)(r * Math.Sin(a)), z1); }
            GL.End();
            GL.Begin(PrimitiveType.TriangleFan);
            GL.Color4(bm.X, bm.Y, bm.Z, 1f); GL.Vertex3(0, 0, z0);
            for (int i = seg; i >= 0; i--) { double a = 2 * Math.PI * i / seg; GL.Vertex3((float)(r * Math.Cos(a)), (float)(r * Math.Sin(a)), z0); }
            GL.End();
        }

        private void ConeY(float r, float yBase, float yTip, int seg, Vector3 col)
        {
            for (int i = 0; i < seg; i++)
            {
                double a0 = 2 * Math.PI * i / seg, a1 = 2 * Math.PI * (i + 1) / seg;
                double am = (a0 + a1) / 2;
                Vector3 n = new Vector3((float)Math.Cos(am), 0, (float)Math.Sin(am));
                float b = 0.55f + 0.45f * Math.Max(0f, Vector3.Dot(n, Light));
                Vector3 c = Shade(col, b);
                GL.Color4(c.X, c.Y, c.Z, 1f);
                GL.Begin(PrimitiveType.Triangles);
                GL.Vertex3((float)(r * Math.Cos(a0)), yBase, (float)(r * Math.Sin(a0)));
                GL.Vertex3((float)(r * Math.Cos(a1)), yBase, (float)(r * Math.Sin(a1)));
                GL.Vertex3(0, yTip, 0);
                GL.End();
            }
        }

        private void Sphere(float r, int nLon, int nLat, Vector3 col)
        {
            GL.Begin(PrimitiveType.QuadStrip);
            for (int lat = 0; lat <= nLat; lat++)
            {
                float phi = -MathHelper.PiOver2 + MathHelper.Pi * lat / nLat;
                float cp = (float)Math.Cos(phi), sp = (float)Math.Sin(phi);
                for (int lon = 0; lon <= nLon; lon++)
                {
                    double th = 2 * Math.PI * lon / nLon;
                    float x = r * cp * (float)Math.Cos(th);
                    float y = r * sp;
                    float z = r * cp * (float)Math.Sin(th);
                    float b = 0.6f + 0.4f * Math.Max(0f, x * Light.X + y * Light.Y + z * Light.Z);
                    Vector3 c = Shade(col, b);
                    GL.Color4(c.X, c.Y, c.Z, 1f);
                    GL.Vertex3(x, y, z);
                }
            }
            GL.End();
        }

        private void Box(float sx, float sy, float sz, float cx, float cy, float cz, Vector3 col)
        {
            float hx = sx / 2, hy = sy / 2, hz = sz / 2;
            GL.Color4(col.X, col.Y, col.Z, 1f);
            GL.Begin(PrimitiveType.Quads);
            // +X
            GL.Vertex3(cx + hx, cy - hy, cz - hz); GL.Vertex3(cx + hx, cy - hy, cz + hz);
            GL.Vertex3(cx + hx, cy + hy, cz + hz); GL.Vertex3(cx + hx, cy + hy, cz - hz);
            // -X
            GL.Vertex3(cx - hx, cy - hy, cz + hz); GL.Vertex3(cx - hx, cy - hy, cz - hz);
            GL.Vertex3(cx - hx, cy + hy, cz - hz); GL.Vertex3(cx - hx, cy + hy, cz + hz);
            // +Y
            GL.Vertex3(cx - hx, cy + hy, cz - hz); GL.Vertex3(cx + hx, cy + hy, cz - hz);
            GL.Vertex3(cx + hx, cy + hy, cz + hz); GL.Vertex3(cx - hx, cy + hy, cz + hz);
            // -Y
            GL.Vertex3(cx - hx, cy - hy, cz + hz); GL.Vertex3(cx + hx, cy - hy, cz + hz);
            GL.Vertex3(cx + hx, cy - hy, cz - hz); GL.Vertex3(cx - hx, cy - hy, cz - hz);
            // +Z
            GL.Vertex3(cx - hx, cy - hy, cz + hz); GL.Vertex3(cx + hx, cy - hy, cz + hz);
            GL.Vertex3(cx + hx, cy + hy, cz + hz); GL.Vertex3(cx - hx, cy + hy, cz + hz);
            // -Z
            GL.Vertex3(cx + hx, cy - hy, cz - hz); GL.Vertex3(cx - hx, cy - hy, cz - hz);
            GL.Vertex3(cx - hx, cy + hy, cz - hz); GL.Vertex3(cx + hx, cy + hy, cz - hz);
            GL.End();
        }

        // ---- 带独立变换的放置辅助（不累积） ----
        private void SegX(float xc, float rP, float rM, float len, int seg, Vector3 col, bool caps = true)
        {
            GL.PushMatrix(); GL.Translate(xc, 0, 0);
            CylinderX(rP, rM, len, seg, col, caps);
            GL.PopMatrix();
        }
        private void SegZ(float zc, float r, float len, int seg, Vector3 col, bool caps = true)
        {
            GL.PushMatrix(); GL.Translate(0, 0, zc);
            CylinderZ(r, len, seg, col, caps);
            GL.PopMatrix();
        }
        private void SphereAt(float x, float y, float z, float r, Vector3 col)
        {
            GL.PushMatrix(); GL.Translate(x, y, z);
            Sphere(r, 20, 14, col);
            GL.PopMatrix();
        }

        // ================= 空间站 =================

        private void SolarWing(float cx, float cy, float cz, int axis, float sign, float len, float width)
        {
            float root = 0.18f, tip = root + len;
            float mid = (root + tip) / 2, span = tip - root;
            if (axis == 2)
                Box(width, 0.05f, span, cx, cy, cz + sign * mid, PanelBlue);
            else if (axis == 0)
                Box(span, 0.05f, width, cx + sign * mid, cy, cz, PanelBlue);
            else
                Box(width, span, 0.05f, cx, cy + sign * mid, cz, PanelBlue);

            GL.Color4(PanelGrid.X, PanelGrid.Y, PanelGrid.Z, 1f);
            GL.Begin(PrimitiveType.Lines);
            if (axis == 2)
            {
                for (int i = 1; i < 4; i++)
                {
                    float zz = cz + sign * (root + span * i / 4);
                    GL.Vertex3(cx - width / 2, cy + 0.03f, zz); GL.Vertex3(cx + width / 2, cy + 0.03f, zz);
                }
                float xx = cx;
                GL.Vertex3(xx, cy + 0.03f, cz + sign * root); GL.Vertex3(xx, cy + 0.03f, cz + sign * tip);
            }
            else if (axis == 0)
            {
                for (int i = 1; i < 4; i++)
                {
                    float xx = cx + sign * (root + span * i / 4);
                    GL.Vertex3(xx, cy + 0.03f, cz - width / 2); GL.Vertex3(xx, cy + 0.03f, cz + width / 2);
                }
                float zz = cz;
                GL.Vertex3(cx + sign * root, cy + 0.03f, zz); GL.Vertex3(cx + sign * tip, cy + 0.03f, zz);
            }
            GL.End();
        }

        private void DockPortX(float r, float x)
        {
            GL.PushMatrix(); GL.Translate(x, 0, 0);
            CylinderX(r, r * 1.12f, 0.35f, 20, DockMetal);
            CylinderX(r * 0.62f, r * 0.62f, 0.42f, 16, DockDark, false);
            GL.PopMatrix();
        }

        private void DockPortSide(float r, float x, float z, int sign)
        {
            GL.PushMatrix(); GL.Translate(x, 0, z);
            CylinderZ(r, 0.35f, 18, DockMetal);
            CylinderZ(r * 0.62f, 0.42f, 14, DockDark, false);
            GL.PopMatrix();
        }

        private void DrawStation()
        {
            const float S = 0.16f;
            GL.Scale(S, S, S);
            const int seg = 24;

            // ---- 天和核心舱（X 轴，+X 神舟侧） ----
            SegX(-6.6f, 2.0f, 2.0f, 3.2f, seg, Hull);          // 资源舱
            SegX(-8.8f, 2.0f, 1.6f, 1.2f, seg, Hull);          // 尾部收口锥
            DockPortX(0.85f, -10.0f);                            // 后向对接口
            SegX(-0.9f, 2.1f, 2.1f, 8.2f, seg, Hull);          // 大柱段
            RingX(2.1f, -0.9f - 2.4f);
            RingX(2.1f, -0.9f + 2.4f);
            SegX(4.0f, 1.3f, 2.1f, 1.6f, seg, Hull);           // 锥形过渡段
            SegX(6.1f, 1.3f, 1.3f, 2.6f, seg, Hull);            // 小柱段
            SphereAt(8.4f, 0, 0, 1.55f, HullLight);            // 节点舱球
            DockPortX(0.85f, 10.1f);                            // 前向对接口
            DockPortSide(0.9f, 8.4f, 1.75f, 1);
            DockPortSide(0.9f, 8.4f, -1.75f, -1);
            SolarWing(-4.2f, 0, 2.1f, 2, 1, 8.5f, 3.4f);        // 核心舱太阳翼
            SolarWing(-4.2f, 0, -2.1f, 2, -1, 8.5f, 3.4f);
            Box(3.2f, 0.10f, 2.4f, 1.4f, -2.4f, 0f, Radiator); // 散热器
            SphereAt(2.8f, 2.3f, 0.7f, 0.7f, Antenna);          // 中继天线

            LabModule(1, seg);   // 问天（+Z）
            LabModule(-1, seg);  // 梦天（-Z）

            // ---- 神舟载人飞船（+X 前向） ----
            GL.PushMatrix(); GL.Translate(13.6f, 0, 0);
            SegX(-1.6f, 1.25f, 1.25f, 2.8f, seg, Hull);         // 轨道舱
            SegX(1.0f, 1.0f, 1.35f, 2.2f, seg, Reentry);        // 返回舱（钟形）
            SegX(3.7f, 1.35f, 1.35f, 3.0f, seg, Hull);          // 推进舱
            DockPortX(0.8f, -3.2f);
            SegX(5.6f, 0.5f, 0.5f, 0.8f, seg, Thruster);        // 发动机
            SolarWing(3.7f, 0, 1.4f, 2, 1, 5.0f, 2.4f);
            SolarWing(3.7f, 0, -1.4f, 2, -1, 5.0f, 2.4f);
            GL.PopMatrix();

            // ---- 天舟货运飞船（-X 后向） ----
            GL.PushMatrix(); GL.Translate(-15.0f, 0, 0);
            SegX(2.4f, 1.7f, 1.7f, 4.6f, seg, Hull);             // 货舱
            SegX(-1.2f, 1.7f, 1.7f, 2.6f, seg, Hull);            // 推进舱
            DockPortX(0.85f, 4.9f);
            SegX(-3.0f, 0.55f, 0.55f, 0.9f, seg, Thruster);
            SolarWing(-0.6f, 0, 1.75f, 2, 1, 5.6f, 2.6f);
            SolarWing(-0.6f, 0, -1.75f, 2, -1, 5.6f, 2.6f);
            GL.PopMatrix();
        }

        private void RingX(float r, float xc)
        {
            GL.PushMatrix(); GL.Translate(xc, 0, 0);
            CylinderX(r * 1.03f, r * 1.03f, 0.14f, 20, Ring, false);
            GL.PopMatrix();
        }

        /// <summary>实验舱（沿 ±Z）：工作舱 + 对接段 + 末端舱 + 大型太阳翼。</summary>
        private void LabModule(int dir, int seg)
        {
            SegZ(dir * 6.6f, 2.1f, 9.0f, seg, Hull);           // 工作舱
            SegZ(dir * 1.6f, 1.5f, 1.6f, seg, Hull);            // 对接段
            SolarWing(0, 0, dir * 9.4f, 0, 1, 13.5f, 4.3f);     // 大型太阳翼
            SolarWing(0, 0, dir * 9.4f, 0, -1, 13.5f, 4.3f);
            if (dir > 0)
                SphereAt(0, 0, dir * 12.6f, 1.75f, HullLight); // 问天气闸舱球
            else
                Box(3.6f, 3.2f, 3.2f, 0, 0, dir * 12.9f, Hull); // 梦天货舱
        }

        // ================= 火箭 =================

        private void DrawRocket()
        {
            const int seg = 24;
            GL.Translate(0f, 0.18f, 0f);

            ConeY(0.28f, 1.32f, 2.02f, seg, RIvory);            // 整流罩头锥
            CylinderY(0.28f, 0.90f, 1.32f, seg, RIvory);       // 整流罩柱段
            CylinderY(0.29f, 0.30f, 0.90f, seg, RWhite);       // 上面级
            CylinderY(0.30f, -0.20f, 0.30f, seg, RWhite);      // 芯级上段
            CylinderY(0.305f, -1.08f, -0.86f, seg, RRed, false); // 红色环带
            CylinderY(0.30f, -1.30f, -0.20f, seg, RWhite);     // 芯级下段
            CylinderY(0.30f, -1.56f, -1.30f, seg, RDark);      // 发动机段
            ConeY(0.12f, -1.78f, -1.56f, seg, RNozzle);        // 主喷口

            foreach (float sx in new[] { -0.43f, 0.43f })
            {
                GL.PushMatrix(); GL.Translate(sx, 0, 0);
                CylinderY(0.13f, -1.50f, 0.55f, seg, RWhite);
                ConeY(0.13f, 0.55f, 0.86f, seg, RIvory);
                ConeY(0.08f, -1.66f, -1.50f, seg, RNozzle);
                GL.PopMatrix();
            }

            Box(0.10f, 0.34f, 0.05f, -0.30f, -1.30f, 0f, RDark);
            Box(0.10f, 0.34f, 0.05f, 0.30f, -1.30f, 0f, RDark);
            Box(0.05f, 0.70f, 0.02f, 0f, 0.20f, 0.30f, RRed);

            DrawFlame(0f, -1.78f, 0.16f, 0.40f, 1.0f);
            DrawFlame(-0.43f, -1.66f, 0.08f, 0.24f, 0.7f);
            DrawFlame(0.43f, -1.66f, 0.08f, 0.24f, 0.7f);
        }

        /// <summary>发动机喷火：外焰橙 / 中焰黄 / 芯白亮，长度脉动，半透明叠加。</summary>
        private void DrawFlame(float x, float yNozzle, float r, float baseLen, float scale)
        {
            float pulse = 1f + 0.12f * (float)Math.Sin(_frame * 0.55);
            float lenOut = baseLen * pulse;
            float lenMid = lenOut * 0.72f;
            float lenCore = lenOut * 0.45f;

            GL.Enable(EnableCap.Blend);
            GL.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
            GL.DepthMask(false);

            GL.PushMatrix(); GL.Translate(x, 0, 0);
            GL.Color4(0.95f, 0.35f, 0.10f, 0.55f * scale);
            ConeY(r, yNozzle, yNozzle - lenOut, 18, new Vector3(0.95f, 0.35f, 0.10f));
            GL.Color4(1.0f, 0.72f, 0.20f, 0.70f * scale);
            ConeY(r * 0.62f, yNozzle, yNozzle - lenMid, 16, new Vector3(1.0f, 0.72f, 0.20f));
            GL.Color4(1.0f, 0.96f, 0.82f, 0.90f * scale);
            ConeY(r * 0.32f, yNozzle, yNozzle - lenCore, 14, new Vector3(1.0f, 0.96f, 0.82f));
            GL.PopMatrix();

            GL.DepthMask(true);
            GL.Disable(EnableCap.Blend);
        }
    }
}
