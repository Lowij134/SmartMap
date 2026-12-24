/* ============================================================================
 * [NOTE] Models/PlaceDetails.cs - Cấu hình các điểm nhấn đơn giản (không có sơ đồ phòng)
 * - Simple(id): Đánh dấu các điểm chỉ hiển thị ảnh & mô tả ("tuong-dai-bac", "be-boi"),
 *   ẩn phần danh sách khoa/phòng/sơ đồ 2D trong BuildingDetailModal & BuildingAdminTab.
 * - Image(id): Trả về đường dẫn ảnh minh họa mặc định cho từng điểm nhấn.
 * ============================================================================ */
namespace MapTesting.Models;

public static class PlaceDetails
{
    public static bool Simple(string id) => id is "tuong-dai-bac" or "be-boi";
    public static string Image(string id) => id switch
    {
        "tuong-dai-bac" => "/images/bac-ho.png",
        "be-boi" => "/images/be-boi.png",
        _ => ""
    };
}
