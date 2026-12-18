using UnityEngine;
using UnityEngine.EventSystems;

namespace DiceTycoon.Client.Board
{
    /// <summary>
    /// 棋盘镜头（正交）：双指缩放、单指拖拽（编辑器里用滚轮和鼠标拖拽）、平滑跟随当前玩家。
    /// 玩家手动操作后暂停跟随一段时间；新的跟随请求（例如轮到下一位）会立即恢复跟随。
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public sealed class BoardCamera : MonoBehaviour
    {
        public float minSize = 2.5f;
        public float maxSize = 7f;
        public float followSize = 3.6f;
        public float smoothTime = 0.25f;
        /// <summary>手动拖拽/缩放后多少秒内不自动跟随</summary>
        public float manualHold = 4f;
        public float wheelSpeed = 0.8f;
        [Tooltip("屏幕顶部被界面（玩家栏）挡住的比例：镜头跟随和看全图时，把目标放在没被挡住的区域中间")]
        public float topInset = 0.17f;
        [Tooltip("屏幕底部被界面（提示条）挡住的比例")]
        public float bottomInset = 0.08f;

        /// <summary>地图底图实际显示的范围（由 BoardView 提供；正式图按自身比例缩放，和估算的不一定一样）</summary>
        public System.Func<Bounds> ArtBoundsSource;

        private Camera _cam;
        private Bounds _bounds = new Bounds(Vector3.zero, new Vector3(20, 10, 0));
        /// <summary>地图底图覆盖的范围：画面尽量不超出它，否则会露出相机背景色</summary>
        private Bounds _art = new Bounds(Vector3.zero, new Vector3(20, 10, 0) * BoardView.BackgroundScale);
        private Transform _follow;
        private Vector3? _focus;
        private float? _targetSize;
        private Vector3 _velocity;
        private float _sizeVelocity;
        private float _manualUntil;
        private Vector3 _lastDragWorld;
        private bool _dragging;
        private float _lastPinchDistance;
        private Vector2 _pressScreen;
        private bool _tapCandidate;
        private float _fittedAspect;
        private Vector3 _fittedArtSize;

        /// <summary>点击棋盘（按下到抬起移动很小、不在 UI 上、不是双指）：参数是世界坐标</summary>
        public event System.Action<Vector3> Tapped;
        /// <summary>移动超过这个像素数就算拖拽而不是点击</summary>
        public float tapSlop = 24f;

        public Camera Camera => _cam != null ? _cam : (_cam = GetComponent<Camera>());

        /// <summary>设置可移动范围，并让整个棋盘进入画面</summary>
        public void FitBoard(Bounds bounds)
        {
            _bounds = bounds;
            _art = new Bounds(bounds.center, bounds.size * BoardView.BackgroundScale);
            var cam = Camera;
            UpdateMaxSize();
            cam.orthographicSize = maxSize;
            SetPosition(bounds.center + Vector3.up * CenterOffset(maxSize));
            _follow = null;
            _focus = null;
            _targetSize = null;
        }

        /// <summary>持续跟随（例如移动中的棋子）</summary>
        public void Follow(Transform target, bool force = true)
        {
            _follow = target;
            _focus = null;
            if (force) _manualUntil = 0;
            if (Camera.orthographicSize > followSize) _targetSize = followSize;
        }

        /// <summary>移到某点后停住</summary>
        public void Focus(Vector3 world, bool force = true)
        {
            _follow = null;
            _focus = world;
            if (force) _manualUntil = 0;
        }

        /// <summary>拉远看全图</summary>
        public void ShowAll()
        {
            _follow = null;
            _focus = _bounds.center;
            _targetSize = maxSize;
            _manualUntil = 0;
        }

        /// <summary>底图范围：底图还没显示（尺寸为 0）时用按棋盘估算的范围</summary>
        private Bounds Art
        {
            get
            {
                if (ArtBoundsSource == null) return _art;
                var b = ArtBoundsSource();
                return b.size.x > 0.01f && b.size.y > 0.01f ? b : _art;
            }
        }

        /// <summary>镜头中心相对目标的上移量：顶部被挡得多，目标要放在可见区域中间，镜头就要往上偏</summary>
        private float CenterOffset(float size) => (topInset - bottomInset) * size;

        /// <summary>
        /// “看全图”时的镜头大小：整个棋盘放进没被界面挡住的区域；
        /// 但不超过底图能盖满屏幕的大小（宁可棋盘边缘稍微被挡，也不露出底图外的背景色）。随屏幕宽高比变化。
        /// </summary>
        private void UpdateMaxSize()
        {
            var cam = Camera;
            var aspect = Mathf.Max(0.1f, cam.aspect);
            var art = Art;
            _fittedAspect = cam.aspect;
            _fittedArtSize = art.size;
            var visible = Mathf.Max(0.3f, 1f - topInset - bottomInset);
            var fitBoard = Mathf.Max(_bounds.extents.y * 1.05f / visible, _bounds.extents.x * 1.05f / aspect);
            var artCap = Mathf.Min(art.extents.y, art.extents.x / aspect);
            maxSize = Mathf.Max(minSize, Mathf.Min(fitBoard, artCap));
        }

        private void LateUpdate()
        {
            var cam = Camera;
            // 分辨率 / 宽高比变了（分屏、折叠屏展开、编辑器切换 Game 视图比例），或底图正式图加载完尺寸变了：重新计算全图大小
            if (!Mathf.Approximately(cam.aspect, _fittedAspect) || (Art.size - _fittedArtSize).sqrMagnitude > 1e-4f)
            {
                var wasAtMax = Mathf.Abs(cam.orthographicSize - maxSize) < 0.01f;
                UpdateMaxSize();
                // 正在看全图时跟着新的全图大小走；否则只保证不超过上限
                if (wasAtMax || cam.orthographicSize > maxSize) cam.orthographicSize = maxSize;
            }

            HandleInput();

            if (Time.unscaledTime >= _manualUntil)
            {
                Vector3? target = _follow != null ? _follow.position : _focus;
                if (target.HasValue)
                {
                    var desired = new Vector3(target.Value.x, target.Value.y + CenterOffset(cam.orthographicSize), transform.position.z);
                    SetPosition(Vector3.SmoothDamp(transform.position, desired, ref _velocity, smoothTime, Mathf.Infinity, Time.unscaledDeltaTime));
                }
                if (_targetSize.HasValue)
                {
                    cam.orthographicSize = Mathf.SmoothDamp(cam.orthographicSize, _targetSize.Value, ref _sizeVelocity, smoothTime, Mathf.Infinity, Time.unscaledDeltaTime);
                    if (Mathf.Abs(cam.orthographicSize - _targetSize.Value) < 0.01f) _targetSize = null;
                }
            }

            // 缩放后画面范围变了，重新约束一次，保证不露出底图外面
            SetPosition(transform.position);
        }

        private void HandleInput()
        {
            var cam = Camera;
            if (Input.touchCount >= 2)
            {
                var t0 = Input.GetTouch(0);
                var t1 = Input.GetTouch(1);
                var dist = Vector2.Distance(t0.position, t1.position);
                if (t1.phase == TouchPhase.Began || _lastPinchDistance <= 0) _lastPinchDistance = dist;
                else
                {
                    var mid = (t0.position + t1.position) / 2;
                    ZoomAt(mid, _lastPinchDistance / Mathf.Max(1f, dist));
                    _lastPinchDistance = dist;
                }
                _dragging = false;
                _tapCandidate = false;
                return;
            }
            _lastPinchDistance = 0;

            // 单指拖拽 / 鼠标左键拖拽
            var pressed = Input.touchCount == 1 ? Input.GetTouch(0).phase != TouchPhase.Ended && Input.GetTouch(0).phase != TouchPhase.Canceled : Input.GetMouseButton(0);
            Vector2 screen = Input.touchCount == 1 ? Input.GetTouch(0).position : (Vector2)Input.mousePosition;
            var began = Input.touchCount == 1 ? Input.GetTouch(0).phase == TouchPhase.Began : Input.GetMouseButtonDown(0);

            if (began)
            {
                // 点在 UI 上不拖棋盘
                var overUi = EventSystem.current != null &&
                             (Input.touchCount == 1 ? EventSystem.current.IsPointerOverGameObject(Input.GetTouch(0).fingerId) : EventSystem.current.IsPointerOverGameObject());
                _dragging = !overUi;
                _tapCandidate = !overUi;
                _pressScreen = screen;
                _lastDragWorld = cam.ScreenToWorldPoint(screen);
            }
            else if (pressed && _dragging)
            {
                var world = cam.ScreenToWorldPoint(screen);
                var delta = _lastDragWorld - world;
                if (delta.sqrMagnitude > 1e-6f)
                {
                    SetPosition(transform.position + new Vector3(delta.x, delta.y, 0));
                    MarkManual();
                }
                _lastDragWorld = cam.ScreenToWorldPoint(screen);
            }
            if (pressed && _tapCandidate && (screen - _pressScreen).sqrMagnitude > tapSlop * tapSlop) _tapCandidate = false;
            var released = Input.touchCount == 1 ? Input.GetTouch(0).phase == TouchPhase.Ended : Input.GetMouseButtonUp(0);
            if (released && _tapCandidate)
            {
                _tapCandidate = false;
                var world = cam.ScreenToWorldPoint(screen);
                world.z = 0;
                Tapped?.Invoke(world);
            }
            if (!pressed) _dragging = false;

            var wheel = Input.mouseScrollDelta.y;
            if (Mathf.Abs(wheel) > 0.01f && (EventSystem.current == null || !EventSystem.current.IsPointerOverGameObject()))
                ZoomAt(Input.mousePosition, Mathf.Pow(1.1f, -wheel * wheelSpeed));
        }

        /// <summary>以屏幕某点为中心缩放（该点下的世界位置保持不动）</summary>
        private void ZoomAt(Vector2 screen, float factor)
        {
            var cam = Camera;
            var before = cam.ScreenToWorldPoint(screen);
            cam.orthographicSize = Mathf.Clamp(cam.orthographicSize * factor, minSize, maxSize);
            var after = cam.ScreenToWorldPoint(screen);
            SetPosition(transform.position + (before - after));
            _targetSize = null;
            MarkManual();
        }

        private void MarkManual()
        {
            _manualUntil = Time.unscaledTime + manualHold;
            _velocity = Vector3.zero;
        }

        /// <summary>
        /// 设置镜头位置：整个画面限制在底图范围内（不只是镜头中心），所以跟随棋盘边缘的棋子时不会露出底图外的背景色。
        /// 某个方向上画面比底图还大（看全图且屏幕比例和底图不同）时，这个方向居中。
        /// </summary>
        private void SetPosition(Vector3 p)
        {
            var cam = Camera;
            var art = Art;
            var halfH = cam.orthographicSize;
            var halfW = halfH * cam.aspect;
            p.x = ClampAxis(p.x, art.min.x, art.max.x, halfW);
            p.y = ClampAxis(p.y, art.min.y, art.max.y, halfH);
            p.z = transform.position.z;
            transform.position = p;
        }

        private static float ClampAxis(float value, float min, float max, float halfView)
        {
            if (max - min <= halfView * 2) return (min + max) / 2;
            return Mathf.Clamp(value, min + halfView, max - halfView);
        }
    }
}
