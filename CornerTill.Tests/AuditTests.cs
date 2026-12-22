using CornerTill.Core;
using Xunit;

namespace CornerTill.Tests;

/// <summary>The audit trail, what a cashier may do in the office, and the screen the till starts with.</summary>
public partial class ShopTests
{
    List<AuditLine> Trail(string search = "") => _s.AuditTrail(_now.AddDays(-1), _now.AddDays(1), search);

    [Fact]
    public void Every_change_is_written_down_with_before_and_after()
    {
        var p = new Product { Name = "Tea 250 g", Code = "77", Price = 50000, Cost = 40000 };
        _s.SaveProduct(p);
        Assert.Equal(("Product added", Owner.Name, ""), (Trail()[0].What, Trail()[0].User, Trail()[0].AllowedBy));
        p = _s.Products().First(x => x.Code == "77");
        p.Price = 52500;
        _s.SaveProduct(p);
        Assert.Equal("Product changed", Trail()[0].What);
        Assert.Contains("Tea 250 g: Sale price: 500.00 → 525.00", Trail()[0].Detail);
        // Saved again with nothing different: nothing happened, so nothing is written.
        var lines = Trail().Count;
        _s.SaveProduct(_s.Products().First(x => x.Code == "77"));
        Assert.Equal(lines, Trail().Count);
        _s.SaveStock(StockKind.InventoryCount, [new() { Product = p, Qty = 7 * Money.One }], note: "Quick inventory");
        Assert.Equal("Stock", Trail()[0].Area);
        Assert.Contains("Tea 250 g: 0 → 7", Trail()[0].Detail);
        _s.DeleteProduct(p);
        Assert.Equal("Product deleted", Trail()[0].What);
        Assert.Contains("in stock 7", Trail()[0].Detail);
        Assert.Equal(4, Trail("tea 250").Count);
    }

    [Fact]
    public void A_change_that_is_refused_leaves_no_line()
    {
        _s.SaveProduct(new() { Name = "One", Code = "901", Price = 100 });
        var lines = Trail().Count;
        Assert.Throws<ShopException>(() => _s.SaveProduct(new() { Name = "Two", Code = "901", Price = 100 }));
        Assert.Throws<ShopException>(() => _s.ImportProducts([["Name", "Sale price"], ["Good", "10"], ["Bad", "ten"]]));
        Assert.Equal(lines, Trail().Count);
        _s.SaveProduct(new() { Name = "Three", Code = "902", Price = 100 }); // and it goes on writing afterwards
        Assert.Equal(lines + 1, Trail().Count);
    }

    [Fact]
    public void A_file_is_one_line_and_not_one_for_each_product()
    {
        var lines = Trail().Count;
        _s.ImportProducts([["Name", "Sale price", "Group", "Unit"], ["A", "10", "New group", "Jar"], ["B", "20", "New group", "Jar"]]);
        Assert.Equal(lines + 1, Trail().Count);
        Assert.Equal("2 added, 0 updated", Trail()[0].Detail);
    }

    [Fact]
    public void The_manager_who_allowed_it_stands_beside_the_cashier()
    {
        var boss = Owner;
        _s.SaveUser(boss, "4321");
        Assert.DoesNotContain(Trail(), l => l.Detail.Contains("4321") || l.What.Contains("4321")); // the PIN itself is never written
        var p = P("Salt", 5000);
        _s.SignIn(Cashier, "");
        Assert.Throws<ShopException>(() => _s.ManagerByPin("9999"));
        var manager = _s.ManagerByPin("4321");
        _s.NoteAllowed("Delete a product", manager);
        _s.Approver = manager.Name;
        _s.DeleteProduct(p);
        _s.Approver = "";
        Assert.Equal(("Product deleted", Cashier.Name, boss.Name), (Trail()[0].What, Trail()[0].User, Trail()[0].AllowedBy));
        Assert.Equal(("Permission", boss.Name), (Trail()[1].Area, Trail()[1].AllowedBy));
        _s.SaveCustomer(new() { Name = "Walk-in Ali" });
        Assert.Equal("", Trail()[0].AllowedBy); // the permission was for one thing
    }

    [Fact]
    public void A_cashier_starts_with_adding_and_selling_only()
    {
        _s.SignIn(Cashier, "");
        foreach (var free in new[] { "discount", "price", "void", "refund", "cash", "drawer", "close" }) Assert.True(_s.May(free), free);
        foreach (var asked in new[] { "product", "stock", "lists", "money", "reports", "settings" }) Assert.False(_s.May(asked), asked);
        Assert.DoesNotContain(Shop.CashierRights, r => r.Text.Contains("delete", StringComparison.OrdinalIgnoreCase)); // a delete cannot be given away
    }

    [Fact]
    public void A_deleted_customer_leaves_the_lists_but_not_the_bills()
    {
        var c = new Customer { Name = "Bilal", Phone = "03001112223", Card = "555111" };
        _s.SaveCustomer(c);
        var o = With((P("Cola", 10000), 1));
        o.Customer = c;
        Pay(o, _s.PaymentTypes().First(t => t.Name == "Credit"));
        Assert.Contains("still owes", Assert.Throws<ShopException>(() => _s.DeleteCustomer(c)).Message);
        var free = new Customer { Name = "Asif", Phone = "03009998887", Card = "777" };
        _s.SaveCustomer(free);
        var o2 = With((P("Cola", 10000), 1));
        o2.Customer = free;
        Pay(o2, _cash);
        _s.DeleteCustomer(free);
        Assert.DoesNotContain(_s.Customers(), x => x.Name == "Asif");
        Assert.Contains(_s.Documents(_now, _now), d => d.CustomerName == "Asif");
        Assert.Equal("Customer deleted", Trail()[0].What);
        _s.SaveCustomer(new() { Name = "Somebody else", Phone = "03009998887", Card = "777" }); // the number is free again
    }

    [Fact]
    public void A_setting_is_written_down_only_when_it_really_changes()
    {
        _s.Set("stock.prevent", true, "Prevent negative inventory");
        Assert.Equal(("Settings", "Prevent negative inventory", "Off → On"), (Trail()[0].Area, Trail()[0].What, Trail()[0].Detail));
        var lines = Trail().Count;
        _s.Set("stock.prevent", true, "Prevent negative inventory");
        _s.Set("some.counter", "5"); // the till's own bookkeeping is no news
        Assert.Equal(lines, Trail().Count);
    }

    [Fact]
    public void Everybody_starts_with_the_classic_screen()
    {
        Assert.Equal("standard", _s.Layout);
        _s.Layout = "easy";
        Assert.Equal("easy", _s.Layout);
        _s.SignIn(Cashier, "");
        Assert.Equal("standard", _s.Layout);
    }
}
