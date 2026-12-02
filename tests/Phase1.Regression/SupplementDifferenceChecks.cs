using TravelPlannerAPI.KnowledgeGraph;
internal static class SupplementDifferenceChecks
{
    static void Check(bool value,string message){if(!value)throw new Exception(message);Console.WriteLine("PASS "+message);}
    public static void Run()
    {
        foreach(var (field,a,b,kind) in new (string,string?,string?,string)[]{
            ("photon.street","Tô Hiến Thành"," TO HIEN THANH  ","format_only"),
            ("photon.street","Tra\u0302\u0300n Phu\u0301","Trần Phú","format_only"),
            ("photon.street","Đường 3/4","Đường 34","different"),
            ("photon.street","Ngô Quyền","Đồi Mai Anh","different"),
            ("photon.street","Trần Phú","Hồ Tùng Mậu","different"),
            ("photon.street","Đường Trần Phú","Trần Phú","different"),
            ("photon.housenumber","38/7","387","different"),
            ("photon.housenumber","38/7","38/7A","different"),
            ("photon.housenumber","01","1","different"),
            ("photon.name","Dinh I","Dinh II","different"),
            ("photon.name","Leuleu Hostel 1","Leuleu Hostel 2","different"),
            ("photon.name","Café Tùng","CAFE  TUNG","format_only"),
            ("photon.latitude","11.94","11.9400","format_only"),
            ("photon.latitude","11.94","11.94001","different"),
            ("photon.latitude","NaN","NaN","different"),
            ("photon.longitude","Infinity","Infinity","different"),
            ("photon.street","Trần Phú",null,"missing_in_source"),
            ("photon.housenumber",null,"17","missing_in_catalog"),
            ("photon.street","Trần Phú","Trần Phú","same")})
            Check(KgSupplementDifferences.Kind(field,a,b)==kind,$"{field}: {a} / {b} -> {kind}");
        var s=PhotonParser.Parse(SupplementStagingChecks.Fixture()).Elements.Single();
        var t=new OsmSupplementTarget(1,"r",s.Name,[],"transport",s.HouseNumber," TO HIEN THANH ",null,s.Latitude,s.Longitude,[]);
        var c=OsmSupplementMatcher.Compare(t,new(null,[s]));
        Check(KgSupplementDifferences.Explain(t,c).Category=="format_only","compatible single source with spelling-only differences is explained without approval");
        Check(KgSupplementDifferences.Explain(t,c with{Matches=[c.Matches[0],c.Matches[0] with{Source=s with{ExternalId="way/2"}}]}).Category=="multiple_candidates","formatting cannot collapse multiple source objects");
        Check(KgSupplementDifferences.Explain(t,c with{State="response_requires_review"}).Category=="incomplete_response","truncated response cannot be called spelling-only");
        Check(KgSupplementDifferences.Explain(t,c with{Matches=[c.Matches[0] with{IdentityCompatible=false,Issues=["ordinal_mismatch"]}]}).Category=="identity_conflict","ordinal conflict outranks formatting");
        Check(KgSupplementDifferences.Explain(t,c with{Matches=[c.Matches[0] with{IdentityCompatible=false,Issues=["street_conflict"]}]}).Category=="address_conflict","street conflict remains held");
        Check(KgSupplementDifferences.Explain(t,c with{Matches=[]}).Category=="no_match","empty source is not interpreted as unchanged");
        var display=t with{Name="Bến xe liên tỉnh Đà Lạt — 01 Tô Hiến Thành",Aliases=[s.Name]};
        var displayComparison=OsmSupplementMatcher.Compare(display,new(null,[s]));
        Check(KgSupplementDifferences.Explain(display,displayComparison).Category=="name_display_difference","short source name and approved display name are distinguished from new address/coordinate values");
        Check(KgSupplementDifferences.Explain(display,displayComparison with{Matches=[displayComparison.Matches[0] with{Source=s with{Latitude=s.Latitude+0.00001}}]}).Category=="new_values","name-display label never hides a coordinate difference");
        Check(KgSupplementDifferences.Explain(display,displayComparison with{Matches=[displayComparison.Matches[0] with{Source=s with{HouseNumber=null}}]}).Category!="name_display_difference","name-display label requires known matching address fields");
        Check(KgSupplementDifferences.Explain(display,displayComparison with{Matches=[displayComparison.Matches[0] with{IdentityCompatible=false,Issues=["ordinal_mismatch"]}]}).Category=="identity_conflict","name-display label cannot bypass a recorded ordinal conflict");
    }
}
