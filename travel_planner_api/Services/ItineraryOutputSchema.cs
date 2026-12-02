using System.Text.Json.Nodes;

namespace TravelPlannerAPI.Services;

internal static class ItineraryOutputSchema
{
    public static JsonNode Create(int days,IEnumerable<string>? placeIds=null)
    {
        var schema = JsonNode.Parse("""
        {
          "type":"object", "required":["title","days"], "additionalProperties":false,
          "properties": {
            "title":{"type":"string","minLength":1,"maxLength":200},
            "days":{"type":"array","items":{
              "type":"object","required":["dayNumber","destinations"],"additionalProperties":false,
              "properties":{
                "dayNumber":{"type":"integer","minimum":1},
                "destinations":{"type":"array","minItems":4,"maxItems":6,"items":{
                  "type":"object","additionalProperties":false,
                  "required":["locationName","address","latitude","longitude","expectedArrivalTime","durationMinutes","activityType","notes","costEstimation"],
                  "properties":{
                    "locationName":{"type":"string","minLength":1,"maxLength":200},
                    "address":{"type":"string","maxLength":500},
                    "latitude":{"type":"null"},
                    "longitude":{"type":"null"},
                    "expectedArrivalTime":{"type":"string","pattern":"^([01][0-9]|2[0-3]):[0-5][0-9]$"},
                    "durationMinutes":{"type":"integer","minimum":1,"maximum":1440},
                    "activityType":{"type":"string","enum":["visit","meal","rest","transfer","logistics"]},
                    "notes":{"type":"string","minLength":80,"maxLength":450},
                    "costEstimation":{"type":"number","minimum":0}
                  }
                }}
              }
            }}
          }
        }
        """)!;
        var array = schema["properties"]!["days"]!;
        array["minItems"] = days;
        array["maxItems"] = days;
        array["items"]!["properties"]!["dayNumber"]!["maximum"] = days;
        var item=array["items"]!["properties"]!["destinations"]!["items"]!;
        item["required"]!.AsArray().Add("placeId");
        var allowed=new JsonArray();allowed.Add((JsonNode?)null);
        foreach(var id in placeIds??[])allowed.Add(id);
        item["properties"]!["placeId"]=new JsonObject{["type"]=new JsonArray("string","null"),["enum"]=allowed};
        return schema;
    }
}
