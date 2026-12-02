using Microsoft.Extensions.Configuration;
namespace TravelPlannerWorker;

public static class WorkerConfiguration
{
    public static string ResolveDirectory(string? configured,string workingDirectory,string outputDirectory)
    {
        var candidates=string.IsNullOrWhiteSpace(configured)
            ?new[]{Path.Combine(workingDirectory,"travel_planner_api"),Path.Combine(workingDirectory,"..","travel_planner_api"),Path.Combine(outputDirectory,"..","..","..","..","travel_planner_api")}
            :new[]{configured};
        foreach(var candidate in candidates)
        {
            var path=Path.GetFullPath(candidate);
            if(File.Exists(Path.Combine(path,"appsettings.json")))return path;
        }
        throw new InvalidOperationException("Không tìm thấy cấu hình dùng chung. Đặt TRAVEL_PLANNER_SHARED_CONFIG_DIR tới thư mục cấu hình API; không đưa chuỗi SQL vào dòng lệnh.");
    }
    public static void Load(ConfigurationManager config,string sharedDirectory,string environment,string outputDirectory,string[] args)
    {
        config.Sources.Clear();
        config.AddJsonFile(Path.Combine(sharedDirectory,"appsettings.json"),false,true)
            .AddJsonFile(Path.Combine(sharedDirectory,$"appsettings.{environment}.json"),true,true)
            .AddJsonFile(Path.Combine(outputDirectory,"worker-settings.json"),false,true)
            .AddEnvironmentVariables().AddCommandLine(args);
        if(string.IsNullOrWhiteSpace(config.GetConnectionString("DefaultConnection")))
            throw new InvalidOperationException("Worker chưa có kết nối SQL DefaultConnection.");
    }
}
