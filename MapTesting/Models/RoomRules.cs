/* ============================================================================
 * [NOTE] Models/RoomRules.cs - Quy tắc mặc định loại phòng theo tòa nhà & danh mục chọn
 * - TypeFor(id): Gợi ý loại phòng mặc định khi tạo phòng mới:
 *   + "nha-hieu-bo" -> "Phòng bộ môn"
 *   + "^nha-e[0-9]+$" -> "Phòng ở học viên"
 *   + "^nha-d[0-9]+$" -> "Phòng học"
 * - Choices: Danh sách 6 loại phòng chuẩn hiển thị trong dropdown quản trị.
 * - Choice() & Set(): Hỗ trợ chọn "Khác" và tự đồng bộ RoomName khi chưa đặt tên riêng.
 * ============================================================================ */
using System.Text.RegularExpressions;
namespace MapTesting.Models;

public static class RoomRules
{
    public static string? TypeFor(string id) => id switch {
        "nha-hieu-bo" => "Phòng bộ môn",
        _ when Regex.IsMatch(id, @"^nha-e[0-9]+$") => "Phòng ở học viên",
        _ when Regex.IsMatch(id, @"^nha-d[0-9]+$") => "Phòng học",
        _ => null
    };

    public static readonly string[] Choices=["Phòng ở học viên","Phòng bộ môn","Phòng lãnh đạo","Phòng học","Phòng thực hành","Văn phòng"];
    public static string Choice(BuildingRoom r)=>Choices.Contains(r.RoomType)?r.RoomType:"Khác";
    public static void Set(BuildingRoom r,string value)
    {
        if (r.RoomName==r.RoomType || string.IsNullOrWhiteSpace(r.RoomName)) r.RoomName=value;
        r.RoomType=value;
    }
}
