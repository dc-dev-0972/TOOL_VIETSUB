namespace TOOL_VIETSUB.Showcase;

public static class ShowcaseCatalog
{
    public const string Ocr = "OCR";
    public const string Translate = "TRANSLATE";
    public const string Voice = "VOICE";
    public const string Clean = "CLEAN";
    public const string Batch = "BATCH";

    public static readonly IReadOnlyList<ShowcaseCategory> Categories =
    [
        new(Ocr, "Bóc phụ đề OCR", "Thuật toán OCR tối ưu", "Nhận diện nhanh, ghép câu trọn nghĩa và canh đúng mốc vào/ra.", 10),
        new(Translate, "Dịch theo ngữ cảnh", "Dịch theo ngữ cảnh", "Giữ tên riêng, xưng hô và phong cách nhất quán từ đầu đến cuối.", 20),
        new(Voice, "Lồng tiếng AI", "Lồng tiếng AI đa nhân vật", "Mỗi nhân vật một giọng, tự cân chỉnh theo thời lượng câu thoại.", 30),
        new(Clean, "Xoá sub cứng", "Xoá phụ đề cứng", "Chọn vùng xử lý trực quan, làm sạch khung hình trước khi ghép sub mới.", 40),
        new(Batch, "Batch Mode", "Batch Mode", "Xếp hàng nhiều video và chạy trọn quy trình với ít thao tác hơn.", 50),
    ];

    public static bool TryGet(string? code, out ShowcaseCategory category)
    {
        category = Categories.FirstOrDefault(item =>
            string.Equals(item.Code, code?.Trim(), StringComparison.OrdinalIgnoreCase))!;
        return category is not null;
    }

    public static ShowcaseCategory GetRequired(string? code) =>
        TryGet(code, out var category)
            ? category
            : throw new InvalidOperationException("Nhóm showcase không hợp lệ.");
}

public sealed record ShowcaseCategory(
    string Code,
    string Label,
    string DefaultTitle,
    string DefaultDescription,
    int SortOrder);

public static class ShowcaseVideoStatuses
{
    public const string Draft = "DRAFT";
    public const string Published = "PUBLISHED";
    public const string Hidden = "HIDDEN";
}
