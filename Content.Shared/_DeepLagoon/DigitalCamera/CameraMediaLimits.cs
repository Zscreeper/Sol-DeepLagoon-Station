namespace Content.Shared._DeepLagoon.DigitalCamera;

public static class CameraMediaLimits
{
    public const int Width = 640;
    public const int Height = 360;
    public static bool IsValidLength(bool video, int length) =>
        length > 0 && length <= (video ? DigitalCameraLimits.MaxVideoBytes : DigitalCameraLimits.MaxPhotoBytes);
}
