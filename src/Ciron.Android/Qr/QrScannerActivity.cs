using Android.App;
using Android.Content.PM;
using Android.Graphics;
using Android.Hardware.Camera2;
using Android.OS;
using Android.Views;
using Android.Widget;
using Ciron.Shield.Qr;
using Ciron.UI.Resources;

namespace Ciron.Android.Qr;

/// <summary>
/// QR scanner (RF-QR-01, CU-02): camera preview decoded on the device. The camera permission is
/// asked for here, the first time the scanner opens, and nowhere else. Frames stay in memory and
/// are never stored or sent (RF-QR-04). The result goes back to <see cref="AndroidQrScanner"/>;
/// nothing is opened from here.
/// </summary>
[Activity(
    Label = "Ciron",
    Theme = "@android:style/Theme.Black.NoTitleBar",
    Exported = false,
    ScreenOrientation = ScreenOrientation.Portrait)]
public class QrScannerActivity : Activity, TextureView.ISurfaceTextureListener
{
    private const int CameraRequest = 41;
    private const int DecodeWidth = 480;
    private const long DecodeIntervalMs = 250;

    private TextureView? _preview;
    private TextView? _hint;
    private CameraDevice? _camera;
    private CameraCaptureSession? _captureSession;
    private Handler? _handler;
    private Bitmap? _frame;
    private int[]? _pixels;
    private long _lastDecode;
    private int _decoding;
    private bool _finished;
    private int _bufferWidth = 1280;
    private int _bufferHeight = 720;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        _handler = new Handler(Looper.MainLooper!);

        var root = new FrameLayout(this);
        root.SetBackgroundColor(Color.Black);

        _preview = new TextureView(this) { SurfaceTextureListener = this };
        root.AddView(_preview, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent, GravityFlags.Center));

        _hint = new TextView(this) { Text = Strings.Qr_Hint, TextSize = 18, Gravity = GravityFlags.Center };
        _hint.SetTextColor(Color.White);
        _hint.SetBackgroundColor(Color.Argb(160, 0, 0, 0));
        _hint.SetPadding(24, 24, 24, 24);
        root.AddView(_hint, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top));

        var close = new Button(this) { Text = Strings.Qr_Close };
        close.SetMinHeight((int)(48 * (Resources?.DisplayMetrics?.Density ?? 1)));
        close.Click += (_, _) => Complete(null);
        root.AddView(close, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Bottom));

        SetContentView(root);

        if (CheckSelfPermission(global::Android.Manifest.Permission.Camera) != Permission.Granted)
        {
            RequestPermissions([global::Android.Manifest.Permission.Camera], CameraRequest);
        }
    }

    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        if (requestCode != CameraRequest)
        {
            return;
        }

        if (grantResults.Length > 0 && grantResults[0] == Permission.Granted)
        {
            OpenCameraIfReady();
        }
        else if (_hint is not null)
        {
            _hint.Text = Strings.Qr_NoCamera; // The user closes the scanner; Ciron does not insist.
        }
    }

    protected override void OnResume()
    {
        base.OnResume();
        OpenCameraIfReady();
    }

    protected override void OnPause()
    {
        CloseCamera();
        base.OnPause();
    }

    protected override void OnDestroy()
    {
        CloseCamera();
        _frame?.Recycle();
        _frame = null;
        if (!_finished)
        {
            AndroidQrScanner.Deliver(null); // Closed with the back button.
        }

        base.OnDestroy();
    }

    public void OnSurfaceTextureAvailable(SurfaceTexture surface, int width, int height) => OpenCameraIfReady();

    public bool OnSurfaceTextureDestroyed(SurfaceTexture surface)
    {
        CloseCamera();
        return true;
    }

    public void OnSurfaceTextureSizeChanged(SurfaceTexture surface, int width, int height)
    {
    }

    public void OnSurfaceTextureUpdated(SurfaceTexture surface)
    {
        var now = SystemClock.ElapsedRealtime();
        if (_finished || _preview is null || now - _lastDecode < DecodeIntervalMs
            || Interlocked.CompareExchange(ref _decoding, 1, 0) != 0)
        {
            return;
        }

        _lastDecode = now;
        try
        {
            var height = Math.Max(1, DecodeWidth * Math.Max(1, _preview.Height) / Math.Max(1, _preview.Width));
            if (_frame is null || _frame.Height != height)
            {
                _frame?.Recycle();
                _frame = Bitmap.CreateBitmap(DecodeWidth, height, Bitmap.Config.Argb8888!);
                _pixels = new int[DecodeWidth * height];
            }

            _preview.GetBitmap(_frame);
            _frame.GetPixels(_pixels!, 0, DecodeWidth, 0, 0, DecodeWidth, height);
            var pixels = (int[])_pixels!.Clone();
            _ = Task.Run(() =>
            {
                string? text = null;
                try
                {
                    text = QrDecoder.DecodeArgbPixels(pixels, DecodeWidth, height);
                }
                catch (Exception)
                {
                    // A frame that cannot be decoded is just skipped.
                }
                finally
                {
                    Interlocked.Exchange(ref _decoding, 0);
                }

                if (text is not null)
                {
                    RunOnUiThread(() => Complete(text));
                }
            });
        }
        catch (Exception)
        {
            Interlocked.Exchange(ref _decoding, 0);
        }
    }

    private void Complete(string? text)
    {
        if (_finished)
        {
            return;
        }

        _finished = true;
        AndroidQrScanner.Deliver(text);
        Finish();
    }

    private void OpenCameraIfReady()
    {
        if (_camera is not null || _finished || _preview is not { IsAvailable: true }
            || CheckSelfPermission(global::Android.Manifest.Permission.Camera) != Permission.Granted)
        {
            return;
        }

        try
        {
            if (GetSystemService(CameraService) is not CameraManager manager)
            {
                return;
            }

            var ids = manager.GetCameraIdList() ?? [];
            var id = ids.FirstOrDefault(i =>
                         manager.GetCameraCharacteristics(i).Get(CameraCharacteristics.LensFacing!) is Java.Lang.Integer facing
                         && facing.IntValue() == (int)LensFacing.Back)
                     ?? ids.FirstOrDefault();
            if (id is null)
            {
                return;
            }

            ChooseBufferSize(manager.GetCameraCharacteristics(id));
            FitPreview();
            manager.OpenCamera(id, new DeviceCallback(this), _handler);
        }
        catch (Exception e) when (e is CameraAccessException or Java.Lang.SecurityException or Java.Lang.IllegalArgumentException)
        {
            if (_hint is not null)
            {
                _hint.Text = Strings.Qr_NoCamera;
            }
        }
    }

    // A 16:9 preview near 1280x720 is plenty for a QR code and cheap to decode.
    private void ChooseBufferSize(CameraCharacteristics characteristics)
    {
        if (characteristics.Get(CameraCharacteristics.ScalerStreamConfigurationMap!)
                is not global::Android.Hardware.Camera2.Params.StreamConfigurationMap map)
        {
            return;
        }

        var sizes = map.GetOutputSizes(Java.Lang.Class.FromType(typeof(SurfaceTexture))) ?? [];
        var best = sizes
            .Where(s => s.Width >= s.Height && s.Width <= 1920)
            .OrderBy(s => Math.Abs((s.Width * 9) - (s.Height * 16)))
            .ThenBy(s => Math.Abs(s.Width - 1280))
            .FirstOrDefault();
        if (best is not null)
        {
            _bufferWidth = best.Width;
            _bufferHeight = best.Height;
        }
    }

    // Portrait: the sensor's long side is the height of the view. Keep the picture's proportions.
    private void FitPreview()
    {
        if (_preview?.Parent is not View parent || parent.Width == 0)
        {
            return;
        }

        var width = parent.Width;
        var height = (int)((long)width * _bufferWidth / _bufferHeight);
        _preview.LayoutParameters = new FrameLayout.LayoutParams(width, height, GravityFlags.Center);
    }

    private void StartPreview(CameraDevice camera)
    {
        var texture = _preview?.SurfaceTexture;
        if (texture is null)
        {
            camera.Close();
            return;
        }

        _camera = camera;
        texture.SetDefaultBufferSize(_bufferWidth, _bufferHeight);
        var surface = new Surface(texture);
        try
        {
            var request = camera.CreateCaptureRequest(CameraTemplate.Preview);
            request.AddTarget(surface);
            request.Set(CaptureRequest.ControlAfMode!, Java.Lang.Integer.ValueOf((int)ControlAFMode.ContinuousPicture));
#pragma warning disable CA1422 // The list-based overload works on every supported Android version (API 26+).
            camera.CreateCaptureSession([surface], new SessionCallback(this, request), _handler);
#pragma warning restore CA1422
        }
        catch (Exception e) when (e is CameraAccessException or Java.Lang.IllegalStateException or Java.Lang.IllegalArgumentException)
        {
            CloseCamera();
        }
    }

    private void CloseCamera()
    {
        try
        {
            _captureSession?.Close();
            _camera?.Close();
        }
        catch (Exception e) when (e is CameraAccessException or Java.Lang.IllegalStateException)
        {
            // Already closed by the system.
        }

        _captureSession = null;
        _camera = null;
    }

    private sealed class DeviceCallback(QrScannerActivity owner) : CameraDevice.StateCallback
    {
        public override void OnOpened(CameraDevice camera) => owner.StartPreview(camera);

        public override void OnDisconnected(CameraDevice camera)
        {
            camera.Close();
            owner._camera = null;
        }

        public override void OnError(CameraDevice camera, CameraError error)
        {
            camera.Close();
            owner._camera = null;
        }
    }

    private sealed class SessionCallback(QrScannerActivity owner, CaptureRequest.Builder request) : CameraCaptureSession.StateCallback
    {
        public override void OnConfigured(CameraCaptureSession session)
        {
            if (owner._camera is null)
            {
                session.Close();
                return;
            }

            owner._captureSession = session;
            try
            {
                session.SetRepeatingRequest(request.Build(), null, owner._handler);
            }
            catch (Exception e) when (e is CameraAccessException or Java.Lang.IllegalStateException)
            {
                owner.CloseCamera();
            }
        }

        public override void OnConfigureFailed(CameraCaptureSession session) => owner.CloseCamera();
    }
}
