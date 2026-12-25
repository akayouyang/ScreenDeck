using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Encodings.Web;

namespace ScreenDeck.Sunshine;

public static class AppCatalog
{
    public const string Name="ScreenDeck - vivo Portrait";
    const string Marker="screendeck-owner";
    const string Owner="ScreenDeck.v1.vivo";
    static readonly JsonSerializerOptions Options=new() { Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static JsonObject Entry(string agent)
    {
        if (!Path.IsPathFullyQualified(agent) || agent.IndexOfAny(['"','$','\n','\r','%'])>=0 ||
            !Path.GetFileName(agent).Equals("ScreenDeck.Agent.exe",StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Unsupported agent path");
        string command="\""+agent+"\" ";
        return new JsonObject
        {
            ["name"]=Name, [Marker]=Owner, ["image-path"]="desktop.png",
            ["working-dir"]=Path.GetDirectoryName(agent),
            ["cmd"]=command+"sun-session", ["auto-detach"]=false, ["wait-all"]=false,
            ["elevated"]=false, ["exit-timeout"]=1,
            ["prep-cmd"]=new JsonArray(new JsonObject
            {
                ["do"]=command+"sun-do", ["undo"]=command+"sun-undo", ["elevated"]=false
            })
        };
    }

    // Edit just one array item. Keep the original UTF-8 bytes, order, whitespace,
    // global environment, app commands and unknown keys everywhere else.
    public static byte[] Edit(byte[] input,string agent,string operation)
    {
        if (operation is not ("install" or "repair" or "uninstall")) throw new ArgumentException(nameof(operation));
        int bom=input.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? 3 : 0;
        var reader=new Utf8JsonReader(input.AsSpan(bom));
        if (!reader.Read() || reader.TokenType!=JsonTokenType.StartObject) throw new JsonException();
        var items=new List<(int Start,int End,JsonObject Node)>();
        int arrayEnd=-1;
        bool env=false;
        while (reader.Read() && reader.TokenType!=JsonTokenType.EndObject)
        {
            string? key=reader.GetString();
            if (!reader.Read()) throw new JsonException();
            if (key=="env")
            {
                if (env || reader.TokenType!=JsonTokenType.StartObject) throw new JsonException("Invalid env");
                env=true;
            }
            if (key!="apps") { reader.Skip(); continue; }
            if (arrayEnd>=0 || reader.TokenType!=JsonTokenType.StartArray) throw new JsonException("Invalid apps");
            while (reader.Read() && reader.TokenType!=JsonTokenType.EndArray)
            {
                int start=checked((int)reader.TokenStartIndex)+bom;
                var node=JsonNode.Parse(ref reader)?.AsObject() ?? throw new JsonException();
                items.Add((start,checked((int)reader.BytesConsumed)+bom,node));
            }
            arrayEnd=checked((int)reader.TokenStartIndex)+bom;
        }
        if (reader.Read() || !env || arrayEnd<0) throw new JsonException("Invalid catalog");
        var expected=Entry(agent);
        var matching=items.Where(i=>i.Node[Marker]?.ToString()==Owner ||
            string.Equals(i.Node["name"]?.ToString(),Name,StringComparison.OrdinalIgnoreCase)).ToList();
        if (matching.Count>1 || matching.Any(i=>i.Node[Marker]?.ToString()!=Owner || i.Node["name"]?.ToString()!=Name))
            throw new IOException("Duplicate, renamed or unowned app, refusing change");

        byte[] Splice(int start,int end,string text) =>
            [..input.AsSpan(0,start),..Encoding.UTF8.GetBytes(text),..input.AsSpan(end)];
        string value=expected.ToJsonString(Options);
        if (matching.Count==0)
        {
            if (operation=="uninstall") return input;
            int at=items.Count==0 ? arrayEnd : items[^1].End;
            return Splice(at,at,(items.Count==0 ? "" : ",\n    ")+value);
        }
        var item=matching.Single();
        bool equal=JsonNode.DeepEquals(item.Node,expected);
        if (operation=="repair") return equal ? input : Splice(item.Start,item.End,value);
        if (!equal) throw new IOException("Managed entry changed, review before repair");
        if (operation=="install") return input;
        int index=items.IndexOf(item);
        if (index>0) return Splice(items[index-1].End,item.End,"");
        return Splice(item.Start,items.Count>1 ? items[1].Start : item.End,"");
    }
}

