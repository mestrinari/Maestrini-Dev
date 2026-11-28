using System.IO;
using System.Text.Json;
using MaestriniDev.Models;
namespace MaestriniDev.Services;
public static class NativeRequestStore
{
 public static string StorePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MaestriniDev", "Native", "requests.json");
 public static List<ApiRequest> Load() => !File.Exists(StorePath) ? [] : JsonSerializer.Deserialize<List<ApiRequest>>(File.ReadAllText(StorePath)) ?? [];
 public static void Save(List<ApiRequest> requests)
 {
  Directory.CreateDirectory(Path.GetDirectoryName(StorePath)!);
  var temp = StorePath + ".tmp";
  File.WriteAllText(temp, JsonSerializer.Serialize(requests, new JsonSerializerOptions { WriteIndented = true }));
  File.Move(temp, StorePath, true);
 }
}
