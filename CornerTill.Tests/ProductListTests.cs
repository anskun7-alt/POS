using CornerTill.Core;

namespace CornerTill.Tests;

/// <summary>The shop's own product list coming in from a file, and who may change it afterwards.</summary>
public partial class ShopTests
{
    const string OtherTill = "Name,ProductGroup,SKU,Barcode,MeasurementUnit,Cost,Markup,Price,Tax,IsTaxInclusivePrice,IsPriceChangeAllowed,IsUsingDefaultQuantity,IsService,IsEnabled,Description\n";

    [Fact]
    public void The_product_file_of_another_till_is_read_as_it_is()
    {
        var rows = Shop.ParseCsv(OtherTill +
            "BREAD LARGE,BAKERY,1,,,160,25,200.0,,1,0,1,0,1,\n" +
            "LEMON SANDWICH,BISCUITS,38,8964002759217|8964002759255,,36.72,36.1656,50.0,0.5,1,0,1,0,1,\n" +
            "PORRIDGE,CEREAL,,8962014250708,,160,25,200.0,,1,0,1,0,1,\n" + // no code of its own
            "OLD THING,,40,,,9.4793,0,40.1999,,0,1,0,1,0,Gone\n" +
            "LAST ONE,,41,,,1,0,2,0.5,1,0,1,0,1,\n");
        Assert.Equal((5, 0), _s.ImportProducts(rows));
        var lemon = _s.ProductByBarcode("8964002759255")!;
        Assert.Equal(("LEMON SANDWICH", "38", "BISCUITS", 5000L, 3672L, 50L, 2), (lemon.Name, lemon.Code, lemon.GroupName, lemon.Price, lemon.Cost, lemon.TaxRate, lemon.Barcodes.Count));
        Assert.Equal("Tax 0.5%", Assert.Single(_s.Taxes()).Name); // one rate, made once, for both products
        var all = _s.Products();
        // After the biggest code of the file: it must not take 39, 40 or 41 from the lines that follow.
        Assert.Equal("42", all.First(p => p.Name == "PORRIDGE").Code);
        var old = all.First(p => p.Name == "OLD THING");
        Assert.Equal((4020L, 948L, false, true, false, true, false, "Gone"), (old.Price, old.Cost, old.TaxIncluded, old.PriceChangeAllowed, old.UseDefaultQuantity, old.IsService, old.Enabled, old.Description));
        Assert.Equal(("BAKERY", true, true), (all.First(p => p.Code == "1").GroupName, all.First(p => p.Code == "1").Enabled, all.First(p => p.Code == "1").TaxIncluded));
        // The same file again: nothing is there twice, also not the one without a code.
        Assert.Equal((0, 5), _s.ImportProducts(rows));
        Assert.Equal(5, _s.Products().Count);
        Assert.Contains("Line 2", Assert.Throws<ShopException>(() => _s.ImportProducts(Shop.ParseCsv("Name,Price,IsEnabled\nX,10,maybe\n"))).Message);
        Assert.Contains("Line 2", Assert.Throws<ShopException>(() => _s.ImportProducts(Shop.ParseCsv("Name,Price,Tax\nX,10,GST\n"))).Message);
    }

    [Fact]
    public void Sample_goods_make_way_for_the_shops_own_list()
    {
        _s.AddSampleProducts();
        var sugar = _s.Products().First(p => p.Name == "Sugar");
        sugar.Name = "Our sugar"; _s.SaveProduct(sugar); // the shop made it its own: it stays
        var cola = _s.Products().First(p => p.Name == "Cola 345 ml");
        Assert.Equal("1", cola.Code);
        var o = With((cola, 1));
        var bill = _s.Checkout(o, [new(_cash, o.Totals.Total)], o.Totals.Total);
        Assert.Equal(22, _s.SampleProducts().Count);

        var dir = Directory.CreateTempSubdirectory("till-list-").FullName;
        try
        {
            var file = Path.Combine(dir, "products.csv");
            var start = new ShopStart { Name = "Blue Shop", Products = "products.csv" };
            Assert.Null(_s.AddStartProducts(start, dir)); // no file yet
            Assert.Null(_s.AddStartProducts(new() { Name = "Blue Shop" }, dir));
            // A mistake in the file: nothing is read and the sample goods are still there.
            File.WriteAllText(file, OtherTill + "BREAD,BAKERY,1,111111,,160,25,200,,1,0,1,0,1,\nBAD,,2,,,1,0,abc,,1,0,1,0,1,\n");
            Assert.Contains("Line 3", Assert.Throws<ShopException>(() => _s.AddStartProducts(start, dir)).Message);
            Assert.Equal(23, _s.Products().Count);

            File.WriteAllText(file, OtherTill + "BREAD,BAKERY,1,111111,,160,25,200,,1,0,1,0,1,\nRUSK,BAKERY,2,,,110,27,140,,1,0,1,0,1,\n");
            Assert.Equal((2, 0, 22), _s.AddStartProducts(start, dir));
            Assert.Equal(["BREAD", "Our sugar", "RUSK"], _s.Products().Select(p => p.Name).Order(StringComparer.Ordinal));
            Assert.Equal(("BREAD", 20000L, 0L), (_s.ProductByBarcode("111111")!.Name, _s.Products().First(p => p.Code == "1").Price, _s.StockOf(_s.Products().First(p => p.Code == "1").Id)));
            Assert.Empty(_s.SampleProducts());
            Assert.Equal(["BAKERY", "Grocery"], _s.Groups().Select(g => g.Name).Order(StringComparer.Ordinal)); // Grocery still holds the shop's sugar
            Assert.Contains(_s.Documents(_now.AddDays(-1), _now.AddDays(1)), d => d.Number == bill.Number); // the bill with the cola is still a bill

            // The same file is read once. A price changed in the program afterwards stays.
            var bread = _s.Products().First(p => p.Code == "1"); bread.Price = 21000; _s.SaveProduct(bread);
            Assert.Null(_s.AddStartProducts(start, dir));
            Assert.Equal(21000, _s.Products().First(p => p.Code == "1").Price);
            // A new version of the file is read again: the same products are updated, never added twice.
            File.WriteAllText(file, OtherTill + "BREAD,BAKERY,1,111111,,160,25,220,,1,0,1,0,1,\nRUSK,BAKERY,2,,,110,27,140,,1,0,1,0,1,\nBUN,BAKERY,3,,,25,60,40,,1,0,1,0,1,\n");
            Assert.Equal((1, 2, 0), _s.AddStartProducts(start, dir));
            Assert.Equal((4, 22000L), (_s.Products().Count, _s.Products().First(p => p.Code == "1").Price));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Reading_a_file_by_hand_can_take_the_sample_goods_off_first()
    {
        _s.AddSampleProducts();
        var rows = Shop.ParseCsv("Code,Name,Sale price\n1,Bread,200\n");
        // Left in, the file turns the sample product with code 1 into the bread: that is why the screen asks.
        Assert.Equal((1, 0), _s.ImportProducts(rows, withoutSamples: true));
        Assert.Equal("Bread", Assert.Single(_s.Products()).Name);
        Assert.Empty(_s.Groups());
    }

    [Fact]
    public void A_cashier_adds_products_freely_but_a_change_needs_the_manager()
    {
        Assert.Contains(Shop.CashierRights, r => r.Key == "product");
        Assert.True(_s.May("product"));
        _s.SignIn(Cashier, "");
        Assert.False(_s.May("product")); // to begin with: a manager's PIN for every change
        Assert.True(_s.May("discount"));
        // Adding is nobody's right to give: the cashier's new product is simply there.
        _s.SaveProduct(new() { Name = "Found at the till", Code = _s.NextProductCode(), Price = 5000, Barcodes = ["8961234500017"] });
        Assert.Equal("Found at the till", _s.ProductByBarcode("8961234500017")!.Name);
        _s.Set("cashier.product", "1"); // the owner trusts the cashiers with it
        Assert.True(_s.May("product"));
    }
}
