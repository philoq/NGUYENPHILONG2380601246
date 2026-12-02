using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;
internal static class AddressCorroborationChecks
{
    const string Listing="<h3>Là Việt Coffee</h3><div class='infor_common_cls'><p><em class='ion-location'></em>200, Nguyễn Công Trứ, Đà Lạt</p><p>Tel: 123</p></div><h3>Thực đơn</h3><footer>95b Hai Bà Trưng</footer>";
    const string Register="<h1 class='tt-news'>Danh sách Doanh nghiệp/hộ kinh doanh/cá nhân kinh doanh dự kiến kiểm tra trong Quý II/2026 trên địa bàn tỉnh Lâm Đồng</h1><span title='Thời gian đăng'>13/04/2026 15:19</span><table><tr><td>148</td><td>Chợ Đà Lạt Center</td><td>Địa chỉ khác, Đà Lạt</td></tr><tr><td>149</td><td>Chợ Đà Lạt Thuộc UBND Phường Xuân Hương - Đà Lạt</td><td>Nguyễn Thị Minh Khai, Xuân Hương-Đà lạt</td></tr></table>";
    sealed class NoNetwork:HttpMessageHandler{protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r,CancellationToken ct)=>throw new Exception("No external fetch expected in review");}
    sealed class SizedHandler(int bytes):HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r,CancellationToken ct)
        {
            if(r.RequestUri!.AbsolutePath=="/robots.txt")return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
            var response=new HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=new StringContent("test")};response.Content.Headers.ContentLength=bytes;return Task.FromResult(response);
        }
    }
    static void Check(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS "+text);}
    static async Task Reject<T>(Func<Task> call,string text)where T:Exception{try{await call();}catch(T){Console.WriteLine("PASS "+text);return;}throw new Exception(text);}
    public static async Task Run()
    {
        var now=DateTime.UtcNow;var listing=AddressSourceParser.LavietListing(Listing,"La Viet Coffee",now)!;
        Check(listing.HouseNumber=="200" && listing.Street=="Nguyễn Công Trứ" && listing.IdentityScope=="named_place_listing","tourism listing matches brand and structured address without reading publisher footer");
        Check(AddressSourceParser.LavietListing(Listing,"Other Cafe",now)==null,"listing rejects another business name");
        Check(AddressSourceParser.LavietListing(Listing.Replace("<p>Tel: 123</p>","<p class='ion-location'>4D Trần Quý Cáp, Đà Lạt</p>"),"La Viet Coffee",now)==null,"multiple address fields cannot produce a guessed branch match");
        var register=AddressSourceParser.MarketRegister(Register,"Chợ Đà Lạt",now)!;
        Check(register.Street=="Nguyễn Thị Minh Khai" && register.PublishedOn==new DateOnly(2026,4,13) && register.HouseNumber==null,"2026 official table supplies exact market row, publication date and street-level evidence");
        Check(AddressSourceParser.MarketRegister(Register,"Chợ đêm Đà Lạt",now)==null && AddressSourceParser.MarketRegister(Register,"Chợ Đà Lạt Center",now)==null,"table does not merge market with neighboring Center row or night market");
        Check(AddressSourceParser.MarketRegister(Register.Replace("<td>149</td>","<td>150</td>"),"Chợ Đà Lạt",now)==null,"unexpected table row number requires new parser review");
        Check(AddressSourceParser.MarketRegister(Register.Replace("13/04/2026 15:19","unknown"),"Chợ Đà Lạt",now)==null,"table cannot use fetch time in place of missing publication date");
        Check(AddressSourceParser.MarketRegister(Register.Replace("Quý II/2026","Quý II/2025"),"Chợ Đà Lạt",now)==null,"different period document is not silently accepted");
        Check(AddressSourceParser.MarketRegister(Register.Replace("</table>","<tr><td>149</td><td>Chợ Đà Lạt Thuộc UBND Phường Xuân Hương - Đà Lạt</td><td>Đường khác, Đà Lạt</td></tr></table>"),"Chợ Đà Lạt",now)==null,"duplicate target rows stay ambiguous");
        var branch=listing with{Provider="laviet",PublisherGroup="laviet",Url=AddressSourceClient.LavietBranchesUrl,Name="Là Việt Nguyễn Công Trứ",IdentityScope="branch_candidate"};
        var other=branch with{Name="Là Việt Trần Quý Cáp",HouseNumber="4D",Street="Trần Quý Cáp",Address="4D Trần Quý Cáp, Đà Lạt"};
        KgAddressDiscoveryBody Body(string name,AddressSourceFact[] sources,string[] reasons)=>new(KgAddressDiscovery.Policy,AddressSourceParser.Version,name,new string('a',64),null,null,sources,reasons);
        var body=Body("La Viet Coffee",[branch,other,listing],["branch_identity_requires_review"]);
        var resolved=AddressReviewCorroboration.Resolve(body);
        Check(resolved.BranchConfirmationRequired && resolved.Body.Sources.Length==2 && resolved.Body.Sources.Any(f=>f.IdentityScope=="branch_matched_listing") && body.Sources.Length==3,"one exact house/street match proposes a branch while immutable source alternatives stay intact");
        Check(AddressReviewCorroboration.Resolve(body with{Sources=[branch,other]}).Body.Reasons.Contains("branch_identity_requires_review"),"official brand directory alone does not identify catalog branch");
        Check(!AddressReviewCorroboration.Resolve(body with{Sources=[branch,other,listing with{HouseNumber="20"}]}).BranchConfirmationRequired,"partial house numbers cannot corroborate a branch");
        Check(!AddressReviewCorroboration.Resolve(body with{Sources=[branch,branch with{Name="Duplicate branch"},listing]}).BranchConfirmationRequired,"two matching branches cannot select first even with identical address");
        Check(!AddressReviewCorroboration.Resolve(body with{Sources=[branch,other,listing with{Name="Other Cafe"}]}).BranchConfirmationRequired,"supporting address must belong to matching catalog name");
        var historical=register with{Provider="visitlamdong-market",Url=AddressSourceClient.MarketArticleUrl,PublishedOn=new(2019,8,2),Street="Đường Nguyễn Thị Minh Khai",IdentityScope="named_article_section"};
        var market=Body("Chợ Đà Lạt",[historical,register],["historical_address_requires_current_source"]);
        var marketResolved=AddressReviewCorroboration.Resolve(market);
        Check(marketResolved.Body.Sources.Length==1 && marketResolved.Body.Sources[0]==register && market.Sources.Length==2,"recent official market row supports same street; historical fact retained only as source history");
        Check(!AddressReviewCorroboration.Resolve(market with{Sources=[historical,register with{Street="Đường khác"}]}).Notes.Contains("market_register_corroborated"),"contradicting old and recent streets stay held");
        Check(!AddressReviewCorroboration.Resolve(market with{Sources=[historical,register with{PublishedOn=new(2020,1,1)}]}).Notes.Contains("market_register_corroborated"),"stale register cannot resolve historical-source guard");
        var entry=new LocationCatalogEntry{Location=new(){Name="La Viet Coffee",Address="Đà Lạt"},VerificationScope="name_only"};
        Check(KgAddressDiscovery.AssessProposal(entry,body,null,null).Reasons.Contains("branch_listing_corroborated"),"review explains matched branch rather than requiring administrator to compare all source alternatives");
        Check(KgAddressDiscovery.AssessProposal(entry,market,null,null).Reasons.Contains("market_register_corroborated"),"review explains 2026 street evidence and does not use 2019 source as the proposal");
        foreach(var url in new[]{AddressSourceClient.MarketRegisterUrl+"?redirect=1",AddressSourceClient.MarketRegisterUrl.Replace("N5458","N5459"),"https://congan.lamdong.gov.vn/other.aspx","https://congan.lamdong.gov.vn.evil.test/robots.txt"})Check(!AddressSourceClient.Allowed(url),"official source boundary rejects unreviewed URL: "+url);
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        await using var kg=new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        entry.Id=6;entry.LocationId=6;entry.Location.LocationId=6;entry.Location.Latitude=11.95;entry.Location.Longitude=108.43;entry.City="Đà Lạt";entry.CityKey="dalat";entry.Kind="cafe";entry.Status="approved";entry.SourceUrl=listing.Url;db.Add(entry);await db.SaveChangesAsync();
        var config=new ConfigurationBuilder().AddJsonFile(Path.GetFullPath("travel_planner_api/appsettings.json")).AddInMemoryCollection(new Dictionary<string,string?>{{"Catalog:EditorUserIds:0","1"}}).Build();
        using(var sizedHttp=new HttpClient(new SizedHandler(4*1024*1024)))
            Check((await new AddressSourceClient(sizedHttp,config).Fetch(AddressSourceClient.MarketRegisterUrl,default)).Error=="source_body_too_large","exact official URL still has a hard three-MiB ceiling");
        using(var sizedHttp=new HttpClient(new SizedHandler(2500000)))
        {
            Check((await new AddressSourceClient(sizedHttp,config).Fetch(AddressSourceClient.LavietListingUrl,default)).Error=="source_body_too_large","ordinary source retains the two-MiB ceiling");
            Check((await new AddressSourceClient(sizedHttp,config).Fetch(AddressSourceClient.MarketRegisterUrl,default)).Html!=null,"only the reviewed large register endpoint accepts a 2.5-MB declared body");
        }
        var actor=new HttpContextAccessor{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"1")],"Tests"))}};var access=new CatalogAccess(actor,config);
        var target=new OsmSupplementTarget(6,entry.Revision,entry.Location.Name,[],"cafe",null,null,"Đà Lạt",11.95,108.43,[]);
        body=body with{TargetHash=KgOntology.Hash(JsonSerializer.Serialize(target)),RegistryHash=new AddressSourceRegistry(config).Read().Hash};
        var json=JsonSerializer.Serialize(body);var row=new KgAddressDiscoveryRun{CatalogId=6,CatalogRevision=entry.Revision,ActorId=1,CreatedAt=DateTime.UtcNow,ExpiresAt=DateTime.UtcNow.AddDays(7),State="source_conflict",PayloadJson=json,PayloadHash=KgOntology.Hash(json)};kg.Add(row);await kg.SaveChangesAsync();
        using var http=new HttpClient(new NoNetwork());var previews=new KgOsmSupplement(db,kg,access,new OsmSupplementClient(http,config),config);
        var service=new KgAddressDiscovery(db,kg,access,new AddressSourceClient(http,config),previews,new KgSupplementStaging(kg,db,access,previews,config),config);
        var form=await service.ProposalForm(row.Id);var catalog=new LocationCatalogService(db,access,addressProposals:service);
        Check(form.BranchConfirmationRequired && form.Draft.Name=="La Viet Coffee" && form.Draft.Latitude==11.95 && form.Draft.HouseNumber=="200","branch proposal preserves catalog name and coordinates and requires separate identity acknowledgement");
        await Reject<ArgumentException>(()=>catalog.Update(6,new(form.Revision,form.Draft,row.Id,true),default),"source checkbox alone cannot stage branch identity link");
        Check(entry.Status=="approved" && !await db.LocationCatalogAudits.AnyAsync(),"rejected incomplete acknowledgement performs no catalog write");
        await catalog.Update(6,new(form.Revision,form.Draft,row.Id,true,true),default);
        Check(entry.Status=="pending" && (await db.LocationCatalogAudits.SingleAsync(a=>a.Action=="address_source_prefill")).Before!.Contains("\"BranchConfirmed\":true"),"explicit two-part acknowledgement stages pending and records branch decision, without approval");
    }
}
