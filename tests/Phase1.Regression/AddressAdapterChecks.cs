using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
internal static class AddressAdapterChecks
{
    const string Branches="<h3>Phường Lâm Viên – Đà Lạt</h3><h4>Là Việt Nguyễn Công Trứ</h4><ul><li><i class='icon-map-pin-fill'></i>200 Nguyễn Công Trứ</li><li>Tel: 123</li></ul><h3>Phường Xuân Hương – Đà Lạt</h3><h4>Là Việt Trần Quý Cáp</h4><ul><li><i class='icon-map-pin-fill'></i>4D Trần Quý Cáp</li></ul><h4>Là Việt Hoà Bình</h4><ul><li><i class='icon-map-pin-fill'></i>Kiosk 01, khu Hoà Bình, Da Lat</li></ul><h2>Chào bạn</h2><h3>Hà Nội</h3><h4>Là Việt Nguyễn Công Trứ</h4><ul><li><i class='icon-map-pin-fill'></i>10 Đường Khác</li></ul><footer>Địa chỉ: 95b Hai Bà Trưng, Đà Lạt</footer>";
    const string Article="<div class='da_ti'><span>02/08/2019</span></div><h2>7. Làng hoa</h2><p>Địa chỉ: Đường khác, Đà Lạt</p><h2><strong>8. Chợ Đà Lạt - Một trong những địa điểm du lịch</strong></h2><p>Địa chỉ: Bạn có thể ghé chợ Đà Lạt tại địa chỉ Đường Nguyễn Thị Minh Khai, Phường 1 Thành Phố Đà Lạt để thưởng thức món ăn.</p><h2>Bài viết liên quan</h2><p>Địa chỉ: Địa chỉ khác, Đà Lạt</p>";
    sealed class Handler:HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r,CancellationToken ct)
        {
            Calls++;var body=r.RequestUri!.AbsoluteUri==AddressSourceClient.LavietBranchesUrl?Branches:r.RequestUri.AbsoluteUri==AddressSourceClient.MarketArticleUrl?Article:null;
            return Task.FromResult(new HttpResponseMessage(body==null?HttpStatusCode.NotFound:HttpStatusCode.OK){Content=new StringContent(body??"")});
        }
    }
    static void Check(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS "+text);}
    public static async Task Run()
    {
        var at=DateTime.UtcNow;
        var branches=AddressSourceParser.LavietBranches(Branches,"La Viet Coffee",at);
        Check(branches.Length==3 && branches.All(b=>b.IdentityScope=="branch_candidate"),"generic brand returns separate Dalat branch candidates, not one guessed address");
        Check(branches.Single(b=>b.Name=="Là Việt Hoà Bình").Street=="khu Hoà Bình" && branches.Single(b=>b.Name=="Là Việt Hoà Bình").HouseNumber==null,"kiosk unit label is not misclassified as a street or house number");
        Check(branches.Single(b=>b.HouseNumber=="200").Street=="Nguyễn Công Trứ" && !branches.Any(b=>b.Address.Contains("95b") || b.Street=="Đường Khác"),"branch extraction excludes corporate footer and other cities");
        var exact=AddressSourceParser.LavietBranches(Branches,"Là Việt Trần Quý Cáp",at);
        Check(exact.Length==1 && exact[0].HouseNumber=="4D" && exact[0].IdentityScope=="exact_branch_name","explicit branch name does not match another branch");
        Check(AddressSourceParser.LavietBranches(Branches,"Other coffee",at).Length==0,"unrelated brand cannot reuse branch addresses");
        Check(AddressSourceParser.LavietBranches(Branches.Replace("<h4>Là Việt Nguyễn Công Trứ</h4>","<h4>Là Việt Nguyễn Công Trứ 2</h4>"),"Là Việt Nguyễn Công Trứ",at).Length==0,"branch numbers stay distinct");
        var withoutFooter=Branches[..Branches.IndexOf("<footer>",StringComparison.Ordinal)];
        Check(AddressSourceParser.LavietBranches(withoutFooter+withoutFooter,"La Viet Coffee",at).Length==0,"duplicate branch blocks remain ambiguous instead of selecting first");
        Check(AddressSourceParser.LavietBranches(Branches.Replace("<i class='icon-map-pin-fill'></i>200 Nguyễn Công Trứ","Tel: 123"),"Là Việt Nguyễn Công Trứ",at).Length==0,"phone text cannot supply a missing branch address");
        var article=AddressSourceParser.MarketArticle(Article,"Chợ Đà Lạt",at)!;
        Check(article.Street=="Đường Nguyễn Thị Minh Khai" && article.HouseNumber==null && article.PublishedOn==new DateOnly(2019,8,2),"named article section supplies only its street and preserves publication date");
        Check(AddressSourceParser.MarketArticle(Article,"Chợ đêm Đà Lạt",at)==null && AddressSourceParser.MarketArticle(Article,"Chợ Đà Lạt Center",at)==null,"market is not merged with night market or Dalat Center");
        Check(AddressSourceParser.MarketArticle(Article.Replace("8. Chợ Đà Lạt -","8. Chợ Đà Lạt Center -"),"Chợ Đà Lạt",at)==null,"similar article heading cannot match a different entity");
        Check(AddressSourceParser.MarketArticle(Article.Replace("02/08/2019","unknown"),"Chợ Đà Lạt",at)==null,"missing publication date cannot be silently replaced by fetch date");
        Check(AddressSourceParser.MarketArticle(Article.Replace("<h2>Bài viết liên quan</h2>","<p>Địa chỉ: Đường Khác, Đà Lạt</p><h2>Bài viết liên quan</h2>"),"Chợ Đà Lạt",at)==null,"multiple address paragraphs in target section remain held");
        Check(AddressSourceClient.Allowed(AddressSourceClient.MarketArticleUrl) && AddressSourceClient.Allowed(AddressSourceClient.LavietBranchesUrl),"only reviewed article and branch endpoints enter network boundary");
        foreach(var u in new[]{AddressSourceClient.MarketArticleUrl+"&redirect=https://evil.test",AddressSourceClient.MarketArticleUrl.Replace("news_40222","news_1"),"https://laviet.coffee/other/","https://laviet.coffee/tu-chung-toi/?redirect=1","https://laviet.coffee.evil.test/tu-chung-toi/"})Check(!AddressSourceClient.Allowed(u),"unapproved source URL remains blocked: "+u);
        var config=new ConfigurationBuilder().AddJsonFile(Path.GetFullPath("travel_planner_api/appsettings.json")).Build();var registry=new AddressSourceRegistry(config);var profile=registry.Read();
        var articleDef=profile.Sources.Single(s=>s.Adapter=="market_article");var branchDef=profile.Sources.Single(s=>s.Adapter=="laviet_branches");
        Check(AddressSourceRegistry.Matches(articleDef,"Chợ Đà Lạt","attraction","dalat") && !AddressSourceRegistry.Matches(articleDef,"Chợ đêm Đà Lạt","attraction","dalat"),"registry limits article to the named market");
        Check(!AddressSourceRegistry.Owns(profile.Sources.Single(s=>s.Adapter=="tourism_slug"),AddressSourceClient.MarketArticleUrl) && AddressSourceRegistry.Owns(articleDef,AddressSourceClient.MarketArticleUrl),"generic tourism adapter cannot claim the query article endpoint");
        using var http=new HttpClient(new Handler());var client=new AddressSourceClient(http,config);
        var branchTarget=new OsmSupplementTarget(6,new string('a',32),"La Viet Coffee",[],"cafe",null,null,"Đà Lạt",11.95,108.43,[]);
        var b=await AddressSourceCollectionRunner.Collect(branchTarget,null,profile,registry,client,default);
        Check(b.Sources.Length==3 && b.Reasons.Contains("branch_identity_requires_review"),"collection records branch identity guard instead of applying the nearest candidate");
        var m=await AddressSourceCollectionRunner.Collect(branchTarget with{CatalogId=2,Name="Chợ Đà Lạt",Kind="attraction"},null,profile,registry,client,default);
        Check(m.Sources.Length==1 && m.Reasons.Contains("historical_address_requires_current_source"),"collection marks historical market evidence for current-source review");
        var entry=new TravelPlannerAPI.Models.LocationCatalogEntry{Location=new(){Name="Chợ Đà Lạt"}};
        KgAddressDiscoveryBody Body(AddressSourceCollection c)=>new(KgAddressDiscovery.Policy,AddressSourceParser.Version,"",new string('a',64),null,null,c.Sources,c.Reasons);
        Check(KgAddressDiscovery.AssessProposal(entry,Body(m),null,null).Group=="held" && KgAddressDiscovery.AssessProposal(entry,Body(b),null,null).Group=="held","neither unresolved branches nor historical evidence can enable prefill");
        var roundtrip=JsonSerializer.Deserialize<AddressSourceFact>(JsonSerializer.Serialize(article))!;
        Check(roundtrip.PublishedOn==article.PublishedOn && roundtrip.DocumentHash==article.DocumentHash && roundtrip.IdentityScope==article.IdentityScope,"stored source fact retains date, identity scope and evidence hash");
    }
}
