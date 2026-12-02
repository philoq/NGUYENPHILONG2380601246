namespace TravelPlannerAPI.KnowledgeGraph;

public sealed record KgCatalogSyncResult(bool Succeeded, string Message, Guid? RunId = null);
public interface IKgCatalogSynchronizer
{
    Task<KgCatalogSyncResult> Sync(CancellationToken ct);
}

// Catalog commits first. Retry refreshes legacy bindings and checks outstanding sourced
// projections independently, so a partial sync does not require approving the catalog again.
public sealed class KgCatalogSynchronizer(KnowledgeGraphService knowledge, Services.CatalogAccess access,
    ILogger<KgCatalogSynchronizer> logger,KgIdentityProjection? identityProjection=null) : IKgCatalogSynchronizer
{
    public async Task<KgCatalogSyncResult> Sync(CancellationToken ct)
    {
        access.RequireEditor();
        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                var preview = await knowledge.Import(new(), ct);
                var result = await knowledge.Import(new(true, preview.Preview.PreviewHash), ct);
                if(identityProjection!=null)await identityProjection.ProjectPublished(ct);
                return new(true, "Đã đồng bộ sang kho tri thức.", result.RunId);
            }
            catch (Exception e) when (e is not UnauthorizedAccessException)
            {
                logger.LogWarning(e, "Catalog KG projection attempt {Attempt} failed; catalog changes remain committed", attempt + 1);
                if (attempt == 1 || ct.IsCancellationRequested) break;
            }
        }
        return new(false, "Danh mục đã lưu, nhưng kho tri thức chưa đồng bộ. Bấm Thử lại đồng bộ; không cần duyệt lại.");
    }
}
