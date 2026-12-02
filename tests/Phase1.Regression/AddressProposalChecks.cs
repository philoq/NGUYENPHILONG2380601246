using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
internal static class AddressProposalChecks
{
    public static void Run()
    {
        void Check(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS "+text);}
        var e=new LocationCatalogEntry{Location=new(){Name="Điểm mẫu",Address="Đà Lạt"},VerificationScope="name_only"};
        var fact=new AddressSourceFact("visitlamdong","https://visitlamdong.vn/vi/chualinhson","Điểm mẫu","120 Nguyễn Văn Trỗi, Đà Lạt","120","Nguyễn Văn Trỗi","title + address",new string('A',64),DateTime.UtcNow,"reported_address","visitlamdong");
        KgAddressDiscoveryBody Body(params AddressSourceFact[] sources)=>new(KgAddressDiscovery.Policy,AddressSourceParser.Version,"Điểm mẫu","",null,null,sources,[]);
        string Group(KgAddressDiscoveryBody b,string? house=null,string? street=null)=>KgAddressDiscovery.AssessProposal(e,b,house,street).Group;
        Check(Group(Body(fact))=="review","one primary reported address can be prepared for human review without mandatory Photon agreement");
        Check(Group(Body(fact,fact with{Street="Thánh Tâm"}))=="held","conflicting source roads cannot select the first result");
        Check(Group(Body(fact,fact with{HouseNumber="12"}))=="held","conflicting house numbers are held even when the street agrees");
        Check(Group(Body(fact) with{PhotonStreet="Trần Thánh Tông"})=="held","recorded Photon address conflict stays separate");
        Check(Group(Body(fact),street:"Trần Phú")=="held" && Group(Body(fact),house:"12")=="held","existing catalog components cannot be overwritten through review triage");
        Check(Group(Body(fact with{Street="Hồ Xuân Hương",HouseNumber=null}))=="held","lake-like address labels require role review rather than becoming streets automatically");
        Check(Group(Body(fact with{Street="Đèo Prenn",HouseNumber=null}))=="review","an address without a house number can still be reviewed without inventing one");
        Check(Group(Body(fact with{Role="approach_road_reference"}))=="missing" && Group(Body())=="missing","approach-only and empty sources do not propose contact addresses");
        Check(Group(Body(fact,fact with{Street="Nguyen Van Troi"}))=="review","format-only street differences do not create a false conflict");
        e.VerificationScope="name_address";
        Check(Group(Body(fact))=="held","reviewed unstructured address differences require comparison");
        e.Location.Address="120 Nguyễn Văn Trỗi, Đà Lạt";
        Check(Group(Body(fact))=="covered","reviewed natural attraction address is not sent for redundant approval");
        e.Kind="cafe";
        Check(Group(Body(fact))=="review" && Group(Body(fact),street:"Nguyễn Văn Trỗi")=="covered","missing cafe street uses effective approved fields to avoid repeated reviews");
    }
}
