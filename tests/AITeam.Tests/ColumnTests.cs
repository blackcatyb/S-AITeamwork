using AITeam.Models;

namespace AITeam.Tests;

public class ColumnTests
{
    [Theory]
    [InlineData(1240, 260, 230, true, 260, 230)]
    [InlineData(1600, 400, 500, true, 400, 500)]
    [InlineData(1000, 400, 500, true, 400, 220)] // hẹp: thu cột phải trước
    [InlineData(900, 480, 640, true, 340, 180)]  // rồi đến cột trái
    [InlineData(900, 480, 640, false, 480, 0)]
    [InlineData(1600, 5, 9999, true, 210, 640)]
    [InlineData(1240, double.NaN, -4, true, 260, 230)] // file cài đặt bị sửa sai
    public void Khung_giua_luon_du_cho(double total, double left, double right, bool show, double expectedLeft, double expectedRight) =>
        Assert.Equal((expectedLeft, expectedRight), ColumnWidths.Fit(total, left, right, show));
}