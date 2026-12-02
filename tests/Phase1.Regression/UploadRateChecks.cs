using System.Net;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using SkiaSharp;
using TravelPlannerAPI.Extensions;
using TravelPlannerAPI.Middlewares;
using TravelPlannerAPI.Services;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.DTOs;

internal static class UploadRateChecks
{
    private static int checks;
    private static void Check(bool ok, string message) { if (!ok) throw new Exception(message); checks++; }
    private static async Task Reject<T>(Func<Task> action, string message) where T : Exception
    { try { await action(); } catch (T) { checks++; return; } throw new Exception(message); }
    public static byte[] Picture(SKEncodedImageFormat format = SKEncodedImageFormat.Png, int width = 16, int height = 12)
    {
        using var surface = SKSurface.Create(new SKImageInfo(width, height));
        surface.Canvas.Clear(SKColors.Teal);
        using var image = surface.Snapshot();
        using var data = image.Encode(format, 85);
        return data.ToArray();
    }
    private static IFormFile FileOf(byte[] bytes, string name = "photo.png", string mime = "image/png") =>
        new FormFile(new MemoryStream(bytes), 0, bytes.Length, "imageFile", name) { Headers = new HeaderDictionary(), ContentType = mime };
    public static async Task Run()
    {
        var root = Path.GetFullPath(Path.Combine("tmp", "upload-check-" + Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(root);
        try
        {
            foreach (var format in new[] { SKEncodedImageFormat.Png, SKEncodedImageFormat.Jpeg, SKEncodedImageFormat.Webp })
            {
                var ext = format == SKEncodedImageFormat.Jpeg ? "jpg" : format.ToString().ToLowerInvariant();
                var bytes = Picture(format).Concat(Encoding.UTF8.GetBytes("PRIVATE_TRAILER")).ToArray();
                await using var batch = await SafeImageUpload.Prepare([FileOf(bytes, "../../original." + ext, "application/octet-stream")]);
                var urls = await batch.Write(root, "posts");
                Check(urls.Length == 1 && System.Text.RegularExpressions.Regex.IsMatch(urls[0], "^/uploads/posts/[a-f0-9]{32}\\.jpg$"), "server-generated filename");
                var path = Path.Combine(root, urls[0].TrimStart('/'));
                var normalized = await System.IO.File.ReadAllBytesAsync(path);
                using var decoded = SKCodec.Create(new SKMemoryStream(normalized));
                Check(decoded.EncodedFormat == SKEncodedImageFormat.Jpeg && decoded.Info.Width == 16, "decoded normalized JPEG");
                Check(!Encoding.UTF8.GetString(normalized).Contains("PRIVATE_TRAILER"), "original trailer stripped");
                await batch.DisposeAsync();
                Check(!System.IO.File.Exists(path), "uncommitted image cleaned up");
            }
            await Reject<ArgumentException>(async () => { await using var _ = await SafeImageUpload.Prepare([FileOf(Encoding.UTF8.GetBytes("<svg/>"), "x.svg")]); }, "SVG accepted");
            await Reject<ArgumentException>(async () => { await using var _ = await SafeImageUpload.Prepare([FileOf(Encoding.UTF8.GetBytes("not an image"), "x.jpg", "image/jpeg")]); }, "fake image accepted");
            await Reject<ArgumentException>(async () => { await using var _ = await SafeImageUpload.Prepare([FileOf(Picture(), "x.jpg", "image/jpeg")]); }, "extension mismatch accepted");
            await Reject<ArgumentException>(async () => { await using var _ = await SafeImageUpload.Prepare([FileOf(Picture(), "x.png", "text/html")]); }, "MIME mismatch accepted");
            await Reject<ArgumentException>(async () => { await using var _ = await SafeImageUpload.Prepare([FileOf([])]); }, "empty accepted");
            await Reject<ArgumentException>(async () => { await using var _ = await SafeImageUpload.Prepare([FileOf(Picture()[..25])]); }, "truncation accepted");
            await Reject<UploadLimitException>(async () => { await using var _ = await SafeImageUpload.Prepare(Enumerable.Range(0,11).Select(_ => FileOf(Picture()))); }, "11 files accepted");
            await Reject<UploadLimitException>(async () => { await using var _ = await SafeImageUpload.Prepare([FileOf(new byte[8*1024*1024+1])]); }, "oversize accepted");
            await Reject<UploadLimitException>(async () => { await using var _ = await SafeImageUpload.Prepare(Enumerable.Range(0,4).Select(_ => FileOf(new byte[8*1024*1024]))); }, "batch size accepted");
            await Reject<UploadLimitException>(async () => { await using var _ = await SafeImageUpload.Prepare([FileOf(Picture(width:8193,height:1))]); }, "oversized dimensions accepted");
            var before = Directory.GetFiles(root, "*", SearchOption.AllDirectories).Length;
            await Reject<ArgumentException>(async () => { await using var _ = await SafeImageUpload.Prepare([FileOf(Picture()),FileOf([1,2,3])]); }, "partial invalid batch accepted");
            Check(Directory.GetFiles(root,"*",SearchOption.AllDirectories).Length == before, "invalid batch leaves no file");
            await using (var batch = await SafeImageUpload.Prepare([FileOf(Picture(width:3000,height:100))]))
            {
                var urls = await batch.Write(root, "avatars"); batch.Confirm();
                var path = Path.Combine(root,urls[0].TrimStart('/'));
                using var image = SKBitmap.Decode(path);
                Check(image.Width == 2048 && image.Height <= 100, "large image resized");
                await batch.DisposeAsync();
                Check(System.IO.File.Exists(path), "confirmed image retained");
                SafeImageUpload.DeleteOwned(root,"posts",urls[0]);
                Check(System.IO.File.Exists(path), "other-category image retained");
                SafeImageUpload.DeleteOwned(root,"avatars","/uploads/avatars/../"+Path.GetFileName(path));
                Check(System.IO.File.Exists(path), "traversal deletion rejected");
                SafeImageUpload.DeleteOwned(root,"avatars",urls[0]);
                Check(!System.IO.File.Exists(path), "owned image deleted");
            }
            await CheckStorage(root);
            await CheckOllama();
            await CheckHttp();
            Console.WriteLine($"UPLOAD/RATE CHECKS: {checks} assertions passed.");
        }
        finally
        {
            var parent = Path.GetFullPath("tmp") + Path.DirectorySeparatorChar;
            if (root.StartsWith(parent,StringComparison.OrdinalIgnoreCase)) Directory.Delete(root,true);
        }
    }
    private sealed class EnvironmentStub(string root) : IWebHostEnvironment
    {
        public string WebRootPath { get; set; }=root;
        public IFileProvider WebRootFileProvider { get; set; }=new NullFileProvider();
        public string ApplicationName { get; set; }="fixture";
        public string EnvironmentName { get; set; }="Testing";
        public string ContentRootPath { get; set; }=root;
        public IFileProvider ContentRootFileProvider { get; set; }=new NullFileProvider();
    }
    internal static async Task CheckControllerHttp(IServiceProvider services, HttpClient client, string root)
    {
        var countBefore=checks;
        MultipartFormDataContent Form(string field, params byte[][] images)
        {
            var form=new MultipartFormDataContent();
            foreach(var bytes in images) {
                var content=new ByteArrayContent(bytes);
                content.Headers.ContentType=new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
                form.Add(content,field,"image.png");
            }
            return form;
        }
        using(var form=Form("imageFile",Picture()))
        using(var response=await client.PostAsync("/api/Users/upload-avatar",form))
            Check(response.StatusCode==HttpStatusCode.OK,"avatar multipart binding accepted");
        using(var form=Form("imageFile",Picture(),Picture()))
        using(var response=await client.PostAsync("/api/Users/upload-avatar",form))
            Check(response.StatusCode==HttpStatusCode.BadRequest,"multiple avatar files rejected");
        using(var form=Form("imageFile",new byte[]{1,2,3}))
        using(var response=await client.PostAsync("/api/Users/upload-avatar",form))
            Check(response.StatusCode==HttpStatusCode.BadRequest,"fake avatar rejected");
        using(var form=Form("imageFile",new byte[8*1024*1024+1]))
        using(var response=await client.PostAsync("/api/Users/upload-avatar",form))
            Check(response.StatusCode==HttpStatusCode.RequestEntityTooLarge,"avatar file size enforced over HTTP");
        int posts,images;
        using(var scope=services.CreateScope()) {
            var db=scope.ServiceProvider.GetRequiredService<TravelPlannerDbContext>();
            posts=db.Posts.Count(); images=db.PostImages.Count();
        }
        var filesBefore=Directory.GetFiles(root,"*",SearchOption.AllDirectories).Length;
        using(var form=Form("ImageFiles",Picture(),new byte[]{1,2,3}))
        {
            form.Add(new StringContent("invalid image fixture"),"Content");
            using var response=await client.PostAsync("/api/Posts",form);
            Check(response.StatusCode==HttpStatusCode.BadRequest,"invalid post image batch rejected");
        }
        using(var scope=services.CreateScope()) {
            var db=scope.ServiceProvider.GetRequiredService<TravelPlannerDbContext>();
            Check(db.Posts.Count()==posts && db.PostImages.Count()==images,"invalid batch leaves no post or image rows");
        }
        Check(Directory.GetFiles(root,"*",SearchOption.AllDirectories).Length==filesBefore,"invalid HTTP batch leaves no files");
        using(var form=Form("ImageFiles",Enumerable.Range(0,11).Select(_=>Picture()).ToArray()))
        using(var response=await client.PostAsync("/api/Posts",form))
            Check(response.StatusCode==HttpStatusCode.RequestEntityTooLarge,"post image count enforced over HTTP");
        using(var form=Form("ImageFiles",Picture()))
        {
            form.Add(new StringContent("safe image fixture"),"Content");
            using var response=await client.PostAsync("/api/Posts",form);
            Check(response.StatusCode==HttpStatusCode.OK,"valid post multipart accepted");
        }
        using(var scope=services.CreateScope()) {
            var db=scope.ServiceProvider.GetRequiredService<TravelPlannerDbContext>();
            Check(db.Posts.Count()==posts+1 && db.PostImages.Count()==images+1,"post and image stored together");
            var path=Path.Combine(root,db.PostImages.OrderByDescending(i=>i.ImageId).First().ImageUrl.TrimStart('/'));
            Check(System.IO.File.Exists(path) && path.EndsWith(".jpg"),"post normalized file exists");
        }
        Console.WriteLine($"PASS: upload controller HTTP checks ({checks-countBefore} assertions).");
    }
    private sealed class FailingContext(DbContextOptions<TravelPlannerDbContext> options) : TravelPlannerDbContext(options)
    {
        public bool Fail;
        public override Task<int> SaveChangesAsync(CancellationToken ct=default) => Fail ? throw new DbUpdateException("simulated database outage") : base.SaveChangesAsync(ct);
    }
    private static async Task CheckStorage(string root)
    {
        var options = new DbContextOptionsBuilder<TravelPlannerDbContext>().UseInMemoryDatabase("uploads-"+Guid.NewGuid()).Options;
        await using var db = new FailingContext(options);
        db.Users.Add(new User { UserId=1,Username="upload-host",Email="fixture@example.invalid",PasswordHash="unused",IsHost=true });
        await db.SaveChangesAsync();
        var service = new PropertyService(db,new EnvironmentStub(root));
        var property = await service.CreatePropertyAsync(new CreatePropertyDto { Name="Original",Address="Fixture",PricePerNight=100,Images=[FileOf(Picture())] },1);
        var oldImage=property.PropertyImages.Single();
        var oldPath=Path.Combine(root,oldImage.ImageUrl.TrimStart('/'));
        Check(System.IO.File.Exists(oldPath),"property create writes normalized image");
        await Reject<ArgumentException>(()=>service.UpdatePropertyAsync(property.PropertyId,new UpdatePropertyDto { Name="Invalid",NewImages=[FileOf([1,2,3])],DeletedImageIds=[oldImage.ImageId] },1),"invalid replacement accepted");
        Check(property.Name=="Original" && System.IO.File.Exists(oldPath) && db.Entry(oldImage).State!=EntityState.Deleted,"invalid replacement preserves metadata and old image");
        await Reject<ArgumentException>(()=>service.UpdatePropertyAsync(property.PropertyId,new UpdatePropertyDto { Name="Invalid",DeletedImageIds=[999999] },1),"foreign image deletion accepted");
        await Reject<UnauthorizedAccessException>(()=>service.UpdatePropertyAsync(property.PropertyId,new UpdatePropertyDto { Name="Forbidden",NewImages=[FileOf(Picture())] },2),"other host update accepted");
        var filesBefore=Directory.GetFiles(root,"*",SearchOption.AllDirectories).Length;
        db.Fail=true;
        await Reject<DbUpdateException>(()=>service.UpdatePropertyAsync(property.PropertyId,new UpdatePropertyDto { Name="Failed",NewImages=[FileOf(Picture())],DeletedImageIds=[oldImage.ImageId] },1),"database failure not propagated");
        Check(Directory.GetFiles(root,"*",SearchOption.AllDirectories).Length==filesBefore && System.IO.File.Exists(oldPath),"failed database write cleans only new images");
        db.Fail=false; db.ChangeTracker.Clear();
        property=(await db.Properties.Include(p=>p.PropertyImages).SingleAsync());
        Check(property.Name=="Original" && property.PropertyImages.Single().ImageUrl==oldImage.ImageUrl,"failed write leaves stored record unchanged");
        await service.UpdatePropertyAsync(property.PropertyId,new UpdatePropertyDto { Name="Updated",PricePerNight=100,NewImages=[FileOf(Picture())],DeletedImageIds=[oldImage.ImageId] },1);
        Check(!System.IO.File.Exists(oldPath) && db.PropertyImages.Count()==1,"successful replacement removes old image after save");
        var avatarService=new UserService(db,new ConfigurationBuilder().Build(),new EnvironmentStub(root));
        var avatar=await avatarService.UploadAvatarAsync(1,FileOf(Picture()));
        Check(System.IO.File.Exists(Path.Combine(root,avatar.TrimStart('/'))),"avatar stored");
        filesBefore=Directory.GetFiles(root,"*",SearchOption.AllDirectories).Length;
        db.Fail=true;
        await Reject<DbUpdateException>(()=>avatarService.UploadAvatarAsync(1,FileOf(Picture())),"avatar database failure not propagated");
        Check(Directory.GetFiles(root,"*",SearchOption.AllDirectories).Length==filesBefore && System.IO.File.Exists(Path.Combine(root,avatar.TrimStart('/'))),"avatar failure retains old file and cleans new file");
        db.Fail=false; db.ChangeTracker.Clear();
        Check((await db.Users.SingleAsync()).AvatarUrl==avatar,"stored avatar unchanged after failure");
    }
    private sealed class Handler : HttpMessageHandler
    {
        public Func<CancellationToken,Task<HttpResponseMessage>> Reply = _ => Task.FromResult(Ok());
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token) { Interlocked.Increment(ref Calls); return Reply(token); }
        public static HttpResponseMessage Ok() => new(HttpStatusCode.OK) { Content = new StringContent("{\"response\":\"{\\\"ok\\\":true}\"}") };
    }
    private static async Task CheckOllama()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?> { ["Ollama:BaseUrl"]="http://test-"+Guid.NewGuid().ToString("N"), ["Ollama:MaxConcurrentRequests"]="1" }).Build();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var handler = new Handler { Reply = async ct => { entered.TrySetResult(); await release.Task.WaitAsync(ct); return Handler.Ok(); } };
        using var client = new HttpClient(handler);
        var first = new OllamaService(client,config).GenerateAsync("fixture");
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Reject<AiBusyException>(()=>new OllamaService(client,config).GenerateAsync("second"), "concurrent Ollama accepted");
        Check(handler.Calls==1,"rejected generation never reaches provider");
        release.SetResult(); await first;
        handler.Reply = _ => Task.FromResult(Handler.Ok());
        Check((await new OllamaService(client,config).GenerateAsync("third")).Contains("ok"),"gate released on success");
        handler.Reply = _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
        await Reject<HttpRequestException>(()=>new OllamaService(client,config).GenerateAsync("error"),"provider error ignored");
        handler.Reply = _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("bad-json") });
        await Reject<HttpRequestException>(()=>new OllamaService(client,config).GenerateAsync("invalid"),"provider JSON ignored");
        handler.Reply = async ct => { await Task.Delay(Timeout.Infinite,ct); return Handler.Ok(); };
        await Reject<TimeoutException>(()=>new OllamaService(client,config).GenerateAsync("timeout",timeoutSeconds:1),"timeout ignored");
        handler.Reply = _ => Task.FromResult(Handler.Ok());
        Check((await new OllamaService(client,config).GenerateAsync("after-errors")).Contains("ok"),"gate released after failures and timeout");
    }
    private static async Task CheckHttp()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName="Testing" });
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(s=>s.Listen(IPAddress.Loopback,0));
        foreach(var key in new[]{"LoginPerMinute","RegistrationPerMinute","GenerationPerMinute","UploadsPerMinute"}) builder.Configuration["TrafficLimits:"+key]="2";
        builder.Configuration["TrafficLimits:ConcurrentUploads"]="1";
        builder.Services.ConfigureTrafficProtection(builder.Configuration);
        await using var app = builder.Build();
        app.UseMiddleware<GlobalExceptionMiddleware>();
        app.UseRouting();
        // Synthetic identities only in this isolated fixture; production uses validated JWT before the limiter.
        app.Use(async (ctx,next)=>{ ctx.User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,ctx.Request.Headers["Test-User"].FirstOrDefault()??"a")],"fixture")); await next(ctx); });
        app.UseRateLimiter();
        var handled = 0;
        app.MapPost("/login",()=>{handled++;return Results.Ok();}).RequireRateLimiting("login");
        app.MapPost("/register",()=>Results.Ok()).RequireRateLimiting("registration");
        app.MapPost("/generate",()=>Results.Ok()).RequireRateLimiting("ai-generation");
        app.MapGet("/normal",()=>Results.Ok());
        app.MapGet("/busy",(Func<IResult>)(()=>throw new AiBusyException()));
        app.MapGet("/too-large",(Func<IResult>)(()=>throw new UploadLimitException("fixture")));
        var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        app.MapPost("/upload",async ()=>{ entered.TrySetResult(); await release.Task; return Results.Ok(); }).RequireRateLimiting("uploads");
        await app.StartAsync();
        try
        {
            var url=app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var client = new HttpClient { BaseAddress=new Uri(url) };
            foreach(var path in new[]{"/login","/register","/generate"})
            {
                Check((await client.PostAsync(path,null)).StatusCode==HttpStatusCode.OK,path+" first");
                Check((await client.PostAsync(path,null)).StatusCode==HttpStatusCode.OK,path+" second");
                using var rejected = await client.PostAsync(path,null);
                Check(rejected.StatusCode==HttpStatusCode.TooManyRequests && rejected.Headers.RetryAfter!=null,path+" rate limit and retry header");
                Check((await rejected.Content.ReadAsStringAsync()).Contains("rate_limited"),path+" error code");
            }
            Check(handled==2,"limited request does not execute handler");
            client.DefaultRequestHeaders.Add("X-Forwarded-For","192.0.2.99");
            Check((await client.PostAsync("/login",null)).StatusCode==HttpStatusCode.TooManyRequests,"spoofed forwarding cannot reset quota");
            client.DefaultRequestHeaders.Add("Test-User","b");
            Check((await client.PostAsync("/generate",null)).StatusCode==HttpStatusCode.OK,"separate account quota");
            Check((await client.GetAsync("/normal")).StatusCode==HttpStatusCode.OK,"unrelated route available");
            using var busy=await client.GetAsync("/busy");
            Check(busy.StatusCode==HttpStatusCode.TooManyRequests && busy.Headers.RetryAfter!=null && (await busy.Content.ReadAsStringAsync()).Contains("ai_busy"),"busy response");
            Check((await client.GetAsync("/too-large")).StatusCode==HttpStatusCode.RequestEntityTooLarge,"upload limit maps to 413");
            var pending=client.PostAsync("/upload",null);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Check((await client.PostAsync("/upload",null)).StatusCode==HttpStatusCode.TooManyRequests,"concurrent uploads rejected");
            release.TrySetResult();
            Check((await pending).StatusCode==HttpStatusCode.OK,"first upload finishes");
            Check((await client.PostAsync("/upload",null)).StatusCode==HttpStatusCode.OK,"upload permit released");
        }
        finally { release.TrySetResult(); await app.StopAsync(); }
    }
}
