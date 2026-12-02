using System.Security.Claims;

namespace TravelPlannerAPI.Services;

public sealed class CatalogAccess(IHttpContextAccessor accessor, IConfiguration config)
{
    public int UserId => int.TryParse(accessor.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;
    public bool IsEditor => UserId > 0 && config.GetSection("Catalog:EditorUserIds").GetChildren()
        .Any(item => int.TryParse(item.Value, out var allowed) && allowed == UserId);
    public void RequireEditor()
    {
        if (!IsEditor) throw new UnauthorizedAccessException("Tài khoản chưa được cấp quyền quản lý danh mục địa điểm.");
    }
}
