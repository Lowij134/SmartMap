/* ============================================================================
 * [NOTE] Algorithm/GeoMath.cs - Tính khoảng cách địa lý xấp xỉ phẳng cục bộ (mét)
 * - Hằng số: MetersPerDegLat = 110720m, MetersPerDegLngAtEquator = 111320m.
 * - ApproxMeters(): Quy đổi delta (lng, lat) sang (dx, dy) theo cos(lat) rồi tính
 *   Euclid sqrt(dx² + dy²). Đủ chính xác và rất nhanh cho quy mô khuôn viên trường.
 * ============================================================================ */
namespace MapTesting.Algorithm;

/// <summary>
/// Các phép tính hình học / khoảng cách xấp xỉ trên mặt phẳng cục bộ (phù hợp quy mô khuôn viên).
/// </summary>
public static class GeoMath
{
    public const double MetersPerDegLat = 110720.0;
    public const double MetersPerDegLngAtEquator = 111320.0;

    public static double ApproxMeters(double lng1, double lat1, double lng2, double lat2)
    {
        var dx = (lng2 - lng1) * MetersPerDegLngAtEquator * Math.Cos(lat1 * Math.PI / 180.0);
        var dy = (lat2 - lat1) * MetersPerDegLat;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    public static double ApproxMeters(double lng1, double lat1, double[] coord2)
        => ApproxMeters(lng1, lat1, coord2[0], coord2[1]);
}
