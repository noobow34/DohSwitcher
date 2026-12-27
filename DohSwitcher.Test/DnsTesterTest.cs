namespace DohSwitcher.Test;

[TestClass]
public class DnsTesterTest
{
    [TestMethod]
    public void 応答の内容を判定する()
    {
        var response = new byte[12];
        Assert.IsNotNull(DnsTester.CheckResponse([]));
        Assert.IsNotNull(DnsTester.CheckResponse(response));
        response[2] = 0x80;
        Assert.IsNull(DnsTester.CheckResponse(response));
        response[3] = 5;
        Assert.IsNotNull(DnsTester.CheckResponse(response));
    }
}
