using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Services;

internal static class DanangKnowledgePreview
{
    public static void Run()
    {
        var preview = DanangCatalogReview.Load();
        Require(LocationCatalogService.Key(preview.City) == preview.CityKey && preview.CityKey == "danang" &&
            preview.Places.Length == 2 && preview.Places.Select(p => p.Key).Distinct().Count() == 2,
            "Two distinct Da Nang places normalize to the same regional key.");

        foreach (var place in preview.Places)
        {
            Require(place.CatalogId == null && place.Latitude == null && place.Longitude == null,
                "Preview does not invent a catalog binding or coordinates.");
            Require(place.Observations.All(o => !string.IsNullOrWhiteSpace(o.Locator)),
                "Every field has a source locator.");
            var hours = place.Observations.Single(o => o.Field == "visiting_hours");
            // The validator needs an entity identifier; this is an in-process fixture, not a canonical binding.
            var draft = new KgOperatingDraft(Guid.NewGuid(), hours.SourceUrl, hours.Locator, preview.CheckedAt,
                "Đối chiếu thử hồ sơ địa điểm Đà Nẵng.", ServiceScope:"reference_visiting",
                Hours:new("unknown", "Asia/Ho_Chi_Minh", []), ReportedHours:place.ReportedHours,
                ReferenceFacts:place.Observations.Select(o => new KgPublicReferenceFact(
                    o.Field is "site_address" or "visitor_entrance" ? "access" : "scope", o.Value, o.SourceUrl)).ToArray());
            KgOperatingReview.Validate(draft);
            Require(hours.State == "reference_only" && draft.ValidFrom == null && draft.Hours is { Pattern:"unknown", Windows.Length:0 } &&
                place.ReportedHours is { StartMinute:480, EndMinute:1020 },
                "Published hours pass the shared contract as reference-only, with no dated or weekly schedule.");
        }
        var fineArts = preview.Places.Single(p => p.Key == "danang-fine-arts-museum");
        var main = preview.Places.Single(p => p.Key == "danang-museum-main");
        Require(fineArts.EntranceAddress == null &&
            fineArts.Observations.Count(o => o.Field == "guided_service_hours") == 1 &&
            fineArts.Observations.Single(o => o.Field == "site_address").Value.StartsWith("78 Lê Duẩn"),
            "Fine Arts Museum has its own address and separate guided-service hours, with no fabricated gate.");
        var gate = main.Observations.Single(o => o.Field == "visitor_entrance");
        Require(main.EntranceAddress == gate.Value && gate.Value.StartsWith("31 Trần Phú") &&
            main.Observations.Single(o => o.Field == "site_address").Value.StartsWith("42–44 Bạch Đằng") &&
            main.Observations.Count(o => o is { Field:"opening_notice_hours", State:"historical_conflict" }) == 1,
            "The main museum uses the documented visitor entrance and retains historical hours separately.");
        Require(!CuratedDalatPlanner.Supports(preview.City) &&
            preview.Places.SelectMany(p => p.Observations).All(o => !AddressSourceClient.Allowed(o.SourceUrl)),
            "Region-specific planner and address collector do not silently expand their scope.");
        var drafts = DanangCatalogReview.Drafts();
        foreach (var draft in drafts) LocationCatalogService.Validate(draft);
        Require(drafts.Length == 2 && drafts.All(d => d.AccessLatitude == null && d.AccessLongitude == null) &&
            drafts.Single(d => d.SeedKey == main.Key).Aliases.All(a => !LocationCatalogService.Key(a).Contains("coso2")),
            "Catalog import accepts both drafts, keeps access coordinates unset and does not alias branch 2.");
        var mainDraft = drafts.Single(d => d.SeedKey == main.Key);
        Require(PlaceNameSearch.CompatibleBranch("Bảo tàng Đà Nẵng cơ sở 1", mainDraft.Name, mainDraft.Aliases) &&
            !PlaceNameSearch.CompatibleBranch("Bảo tàng Đà Nẵng cơ sở 2", mainDraft.Name, mainDraft.Aliases) &&
            !PlaceNameSearch.CompatibleBranch("Da Nang Museum Branch 2", mainDraft.Name, mainDraft.Aliases) &&
            !PlaceNameSearch.CompatibleBranch("Bảo tàng Đà Nẵng cơ sở 2", fineArts.Name, []),
            "Seeking branch 2 cannot match branch 1 or the fine arts museum.");
        Console.WriteLine("PASS: Two read-only preview records. No catalog, KG or routing writes.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidDataException(message);
        Console.WriteLine("PASS: " + message);
    }
}
