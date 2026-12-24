/* ============================================================================
 * [NOTE] Models/Lecturer.cs - Model hồ sơ Giảng viên & bộ lọc tra cứu không dấu
 * - Lecturer (sealed record): Lưu Name, Faculty, Department, Subjects, BuildingId,
 *   Room ("Phòng XXX · Tầng Y"), Hours, Email, Phone, Photo, Sample, JobTitle.
 *   + Fold(value): Bỏ dấu tiếng Việt (FormD + thay 'đ' -> 'd' + bỏ NonSpacingMark).
 * - LecturerFilter: Lọc đa tiêu chí (Name, Faculty, Department, Phone, Subject,
 *   Room, Email) dùng trong tab Giảng viên của Test.razor.
 *   + Departments()/SyncDepartment(): Đồng bộ dropdown Bộ môn theo Khoa đã chọn.
 *   + Matches(): Khớp từ khóa tách từ không dấu + so khớp chữ số SĐT.
 * ============================================================================ */
using System.Globalization;
using System.Text;

namespace MapTesting.Models;

public sealed record Lecturer(string Name, string Faculty, string Department,
    string Subjects, string BuildingId, string Room, string Hours, string Email, string? Phone = null, string Photo = "", bool Sample = true, string JobTitle = "Giảng viên")
{
    public static string Fold(string value) => string.Concat(value.ToLowerInvariant()
        .Replace('đ', 'd').Normalize(NormalizationForm.FormD)
        .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark));

}

public sealed class LecturerFilter
{
    public string Name { get; set; } = "";
    public string Faculty { get; set; } = "";
    public string Department { get; set; } = "";
    public string Phone { get; set; } = "";
    public string Subject { get; set; } = "";
    public string Room { get; set; } = "";
    public string Email { get; set; } = "";

    public IEnumerable<string> Departments(IEnumerable<Lecturer> people) =>
        people.Where(p => Faculty == "" || p.Faculty == Faculty)
              .Select(p => p.Department).Where(d => !string.IsNullOrWhiteSpace(d)).Distinct().Order();

    public void SyncDepartment(IEnumerable<Lecturer> people)
    {
        if (!Departments(people).Contains(Department)) Department = "";
    }

    static bool ContainsWords(string? text, string input)
    {
        if (string.IsNullOrWhiteSpace(input)) return true;
        var folded = Lecturer.Fold(text ?? "");
        return Lecturer.Fold(input).Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .All(word => folded.Contains(word, StringComparison.Ordinal));
    }

    static string Digits(string? text) => string.Concat((text ?? "").Where(char.IsDigit));

    public bool Matches(Lecturer person, string building)
    {
        var digits = Digits(Phone);
        return (Faculty == "" || person.Faculty == Faculty)
            && (Department == "" || person.Department == Department)
            && (string.IsNullOrWhiteSpace(Phone) || (digits.Length > 0 && Digits(person.Phone).Contains(digits)))
            && ContainsWords(person.Name, Name)
            && ContainsWords(person.Subjects, Subject)
            && ContainsWords($"{building} {person.Room}", Room)
            && ContainsWords(person.Email, Email);
    }
}
