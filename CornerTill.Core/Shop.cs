using System.Security.Cryptography;
using System.Text;

namespace CornerTill.Core;

/// <summary>Everything the shop keeps. The screens never touch the database themselves.</summary>
public sealed partial class Shop : IDisposable
{
    readonly Db _db;
    readonly Func<DateTime> _clock;
    readonly Dictionary<string, string> _settings = [];

    public Shop(string path, Func<DateTime>? clock = null)
    {
        _clock = clock ?? (() => DateTime.Now);
        _db = new Db(path);
        Seed();
        foreach (var (k, v) in _db.Query("SELECT key, value FROM setting", r => (r.Text("key"), r.Text("value"))))
            _settings[k] = v;
    }

    /// <summary>The first manager of a new shop. Every user, this one too, can be renamed in Management, Users.</summary>
    public const string OwnerName = "Manager";

    public DateTime Now => _clock();
    public void Dispose() => _db.Dispose();

    void Seed() => _db.InTransaction(() =>
    {
        if (_db.Scalar("SELECT COUNT(*) FROM user") > 0) return 0;
        foreach (var (name, part) in new[] { ("Piece", false), ("Box", false), ("Carton", false), ("Can", false),
                     ("Bottle", false), ("Dozen", false), ("Pack", false), ("Kg", true), ("Gram", true), ("Litre", true) })
            _db.Run("INSERT INTO unit (name, allow_fraction) VALUES ($1, $2)", name, part);
        var n = 1;
        foreach (var (name, code, quick, cust, change, paid, key) in new[] {
                     ("Cash", "CASH", true, false, true, true, "F12"), ("Card", "CARD", false, false, false, true, ""),
                     ("Online / bank", "BANK", false, false, false, true, ""), ("Credit", "CREDIT", false, true, false, false, "") })
            _db.Run("INSERT INTO payment_type (name, code, position, quick, customer_required, change_allowed, mark_paid, shortcut) " +
                    "VALUES ($1,$2,$3,$4,$5,$6,$7,$8)", name, code, n++, quick, cust, change, paid, key);
        foreach (var r in new[] { "Customer changed mind", "Entered by mistake", "Out of stock" })
            _db.Run("INSERT INTO void_reason (name) VALUES ($1)", r);
        _db.Run("INSERT INTO user (name, level) VALUES ($1, $2), ($3, $4)", OwnerName, AccessLevel.Manager, "Cashier", AccessLevel.Cashier);
        return 0;
    });

    // ---------------------------------------------------------------- settings

    static readonly Dictionary<string, string> Defaults = new()
    {
        ["device.register"] = "1", ["bill.format"] = BillFormat.Standard, ["backup.auto"] = "1", ["total.whole"] = "0", ["pad.show"] = "0", ["hold.ask"] = "1", ["stock.prevent"] = "0", ["stock.updateCost"] = "1", ["layout.sale"] = "standard", ["layout.rightWidth"] = "430", ["sound"] = "1",
        ["shop.name"] = "My shop", ["shop.currency"] = "Rs",
        ["service.takeaway"] = "1", ["service.dinein"] = "0",
        ["order.defaultQty"] = "1", ["order.rowPerItem"] = "0", ["order.resetOnClose"] = "1",
        ["void.requireReason"] = "1", ["void.trackNew"] = "0",
        ["grid.columns"] = "5", ["grid.rows"] = "5", ["layout.orderWidth"] = "340",
        ["payment.showItems"] = "1", ["payment.quickConfirm"] = "0", ["receipt.ask"] = "1", ["receipt.barcode"] = "1", ["receipt.blackLogo"] = "1", ["receipt.shopCopy.refund"] = "1", ["receipt.shopCopy.credit"] = "1",
        ["receipt.width"] = "80", ["receipt.footer"] = "Thank you for your visit", ["theme"] = "dark",
        ["bar.search"] = "1", ["bar.customer"] = "1", ["bar.transfer"] = "1", ["bar.discount"] = "1",
        ["bar.price"] = "1", ["bar.comment"] = "1", ["bar.new"] = "1", ["bar.refund"] = "1",
        ["layout.easy"] = "0", ["points.per"] = "100", ["points.worth"] = "100", ["scale.mark"] = "21", ["drawer.pin"] = "0",
        ["cashier.discount"] = "1", ["cashier.price"] = "1", ["cashier.void"] = "1", ["cashier.refund"] = "1", ["cashier.cash"] = "1", ["cashier.drawer"] = "1", ["cashier.close"] = "1",
        // Adding is free for a cashier. What changes something that is there already asks for a manager until the shop decides otherwise.
        ["cashier.product"] = "0", ["cashier.stock"] = "0", ["cashier.lists"] = "0", ["cashier.money"] = "0", ["cashier.reports"] = "0", ["cashier.settings"] = "0",
    };

    public string Setting(string key) => _settings.TryGetValue(key, out var v) ? v : Defaults.GetValueOrDefault(key, "");
    public bool Flag(string key) => Setting(key) == "1";
    public int Number(string key) => int.TryParse(Setting(key), out var n) ? n : int.Parse(Defaults.GetValueOrDefault(key, "0"));

    /// <param name="label">What the setting is called on the screen. With it, a change by somebody who is signed in goes into the audit trail.</param>
    public void Set(string key, string value, string? label = null) => Set(key, value, label, v => v);

    public void Set(string key, bool value, string? label = null) => Set(key, value ? "1" : "0", label, v => v == "1" ? "On" : "Off");

    void Set(string key, string value, string? label, Func<string, string> shown)
    {
        var was = Setting(key);
        _db.Run("INSERT INTO setting (key, value) VALUES ($1, $2) ON CONFLICT(key) DO UPDATE SET value = excluded.value", key, value);
        _settings[key] = value;
        if (label != null && was != value && CurrentUser.Id != 0) Note("Settings", label, $"{Blank(shown(was))} → {Blank(shown(value))}");
    }

    // Some things are a person's own taste: the layout, the quick buttons, the number pad. Until somebody chooses, the shop's own setting counts.

    string Own(string key) => $"{key}.u{CurrentUser.Id}";
    public string Mine(string key) => _settings.TryGetValue(Own(key), out var v) ? v : Setting(key);
    public void SetMine(string key, string value) => Set(Own(key), value);

    /// <summary>The manager decides for everybody: each person's own choice is forgotten.</summary>
    public void SetForAll(string key, string value) => _db.InTransaction(() =>
    {
        foreach (var k in _settings.Keys.Where(k => k.StartsWith(key + ".u") && k[(key.Length + 2)..].All(char.IsAsciiDigit)).ToList())
        {
            _db.Run("DELETE FROM setting WHERE key = $1", k);
            _settings.Remove(k);
        }
        Set(key, value);
        return 0;
    });

    /// <summary>easy = few big buttons, standard = every button, visual = product tiles.</summary>
    public string Layout
    {
        get => Mine("layout") is { Length: > 0 } l ? l : Setting("layout.sale") == "visual" ? "visual" : Flag("layout.easy") ? "easy" : "standard";
        set => SetMine("layout", value);
    }

    public ServiceRule Service => new(Flag("service.takeaway"), Flag("service.dinein"));

    public void SetService(ServiceType type, bool on)
    {
        var s = Service;
        var next = type == ServiceType.DineIn ? s with { DineInOn = on } : s with { TakeawayOn = on };
        if (!next.TakeawayOn && !next.DineInOn) throw new ShopException("Keep at least one of takeaway and dine in on.");
        Set(type == ServiceType.DineIn ? "service.dinein" : "service.takeaway", on, type == ServiceType.DineIn ? "Dine in" : "Takeaway");
    }

    public void Backup(string file)
    {
        if (File.Exists(file)) throw new ShopException("A file with this name is already there. Choose another name.");
        _db.Run("VACUUM INTO $1", file);
    }

    // ------------------------------------------------------------------- users

    public User CurrentUser { get; private set; } = new();

    public List<User> Users(bool enabledOnly = false) => _db.Query(
        "SELECT * FROM user WHERE enabled = 1 OR $1 = 0 ORDER BY name", r => new User
        {
            Id = r.Long("id"), Name = r.Text("name"), Level = (AccessLevel)r.Int("level"),
            HasPin = r.Text("pin_hash") != "", Enabled = r.Bool("enabled"),
        }, enabledOnly);

    /// <summary>One user without a PIN means nobody has to sign in.</summary>
    public bool TryAutoSignIn()
    {
        var users = Users(true);
        if (users.Count != 1 || users[0].HasPin) return false;
        CurrentUser = users[0];
        return true;
    }

    public void SignIn(User user, string pin)
    {
        if (!CheckPin(user.Id, pin)) throw new ShopException("Wrong PIN. Try again.");
        CurrentUser = Users(true).FirstOrDefault(u => u.Id == user.Id) ?? throw new ShopException("This user is switched off.");
    }

    /// <summary>True while anybody could sign in as a manager.</summary>
    public bool ManagerWithoutPin => Users(true).Any(u => u.IsManager && !u.HasPin);

    public void SignOut() => CurrentUser = new();

    bool CheckPin(long id, string pin)
    {
        var (hash, salt) = _db.Query("SELECT pin_hash, pin_salt FROM user WHERE id = $1", r => (r.Text("pin_hash"), r.Text("pin_salt")), id).First();
        return hash == "" || CryptographicOperations.FixedTimeEquals(Convert.FromHexString(hash), Hash(pin, Convert.FromHexString(salt)));
    }

    static byte[] Hash(string pin, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(pin), salt, 100_000, HashAlgorithmName.SHA256, 32);

    /// <param name="pin">null = leave the PIN as it is, "" = no PIN.</param>
    public long SaveUser(User u, string? pin)
    {
        u.Name = Need(u.Name, "Enter the user's name.");
        if (pin is { Length: > 0 } && (pin.Length < 4 || !pin.All(char.IsAsciiDigit)))
            throw new ShopException("The PIN must be at least 4 digits.");
        return _db.InTransaction(() =>
        {
            NoTwin("user", u.Id, u.Name, "There is already a user with this name.");
            var (isNew, before) = (u.Id == 0, Was(u.Id, () => Users(), x => x.Id));
            if (u.Id == 0) u.Id = _db.Insert("INSERT INTO user (name, level, enabled) VALUES ($1,$2,$3)", u.Name, u.Level, u.Enabled);
            else _db.Run("UPDATE user SET name=$2, level=$3, enabled=$4 WHERE id=$1", u.Id, u.Name, u.Level, u.Enabled);
            if (_db.Scalar("SELECT COUNT(*) FROM user WHERE level = 1 AND enabled = 1") == 0)
                throw new ShopException("Keep at least one manager switched on.");
            if (pin != null)
            {
                var salt = RandomNumberGenerator.GetBytes(16);
                _db.Run("UPDATE user SET pin_hash=$2, pin_salt=$3 WHERE id=$1", u.Id,
                    pin == "" ? "" : Convert.ToHexString(Hash(pin, salt)), pin == "" ? "" : Convert.ToHexString(salt));
            }
            Changed("Users", "User", isNew, before, u, Facts);
            // That the PIN changed is written down; the PIN itself never is.
            if (pin != null && !(isNew && pin == "")) Note("Users", pin == "" ? "PIN taken off" : "PIN set", u.Name);
            if (CurrentUser.Id == u.Id) CurrentUser = u;
            return u.Id;
        });
    }

    // ------------------------------------------------- units, taxes, void reasons

    public List<Unit> Units(bool enabledOnly = false) => _db.Query(
        "SELECT * FROM unit WHERE enabled = 1 OR $1 = 0 ORDER BY name",
        r => new Unit { Id = r.Long("id"), Name = r.Text("name"), AllowFraction = r.Bool("allow_fraction"), Enabled = r.Bool("enabled") }, enabledOnly);

    public void SaveUnit(Unit u)
    {
        u.Name = Need(u.Name, "Enter the unit's name.");
        NoTwin("unit", u.Id, u.Name, "This unit is already on the list.");
        var (isNew, before) = (u.Id == 0, Was(u.Id, () => Units(), x => x.Id));
        if (u.Id == 0) u.Id = _db.Insert("INSERT INTO unit (name, allow_fraction, enabled) VALUES ($1,$2,$3)", u.Name, u.AllowFraction, u.Enabled);
        else _db.Run("UPDATE unit SET name=$2, allow_fraction=$3, enabled=$4 WHERE id=$1", u.Id, u.Name, u.AllowFraction, u.Enabled);
        Changed("Lists", "Unit", isNew, before, u, Facts);
    }

    public List<Tax> Taxes(bool enabledOnly = false) => _db.Query(
        "SELECT * FROM tax WHERE enabled = 1 OR $1 = 0 ORDER BY name",
        r => new Tax { Id = r.Long("id"), Name = r.Text("name"), Code = r.Text("code"), Rate = r.Long("rate"), Enabled = r.Bool("enabled") }, enabledOnly);

    public void SaveTax(Tax t)
    {
        t.Name = Need(t.Name, "Enter the tax name.");
        if (t.Rate is < 0 or > 10000) throw new ShopException("The rate must be between 0 and 100%.");
        NoTwin("tax", t.Id, t.Name, "This tax is already on the list.");
        var (isNew, before) = (t.Id == 0, Was(t.Id, () => Taxes(), x => x.Id));
        if (t.Id == 0) t.Id = _db.Insert("INSERT INTO tax (name, code, rate, enabled) VALUES ($1,$2,$3,$4)", t.Name, t.Code, t.Rate, t.Enabled);
        else _db.Run("UPDATE tax SET name=$2, code=$3, rate=$4, enabled=$5 WHERE id=$1", t.Id, t.Name, t.Code, t.Rate, t.Enabled);
        Changed("Lists", "Tax rate", isNew, before, t, Facts);
    }

    public List<VoidReason> VoidReasons() =>
        _db.Query("SELECT * FROM void_reason ORDER BY name", r => new VoidReason { Id = r.Long("id"), Name = r.Text("name") });

    public void SaveVoidReason(VoidReason v)
    {
        v.Name = Need(v.Name, "Enter the reason.");
        NoTwin("void_reason", v.Id, v.Name, "This reason is already on the list.");
        var (isNew, before) = (v.Id == 0, Was(v.Id, VoidReasons, x => x.Id));
        if (v.Id == 0) v.Id = _db.Insert("INSERT INTO void_reason (name) VALUES ($1)", v.Name);
        else _db.Run("UPDATE void_reason SET name=$2 WHERE id=$1", v.Id, v.Name);
        Changed("Lists", "Void reason", isNew, before, v, Facts);
    }

    public void DeleteVoidReason(VoidReason v)
    {
        _db.Run("DELETE FROM void_reason WHERE id = $1", v.Id);
        Note("Lists", "Void reason deleted", v.Name);
    }

    // ------------------------------------------------------------ payment types

    public List<PaymentType> PaymentTypes(bool enabledOnly = false) => _db.Query(
        "SELECT * FROM payment_type WHERE (enabled = 1 OR $1 = 0) AND (code <> 'POINTS' OR $2 = 1) ORDER BY position, name", r => new PaymentType
        {
            Id = r.Long("id"), Name = r.Text("name"), Code = r.Text("code"), Position = r.Int("position"),
            Enabled = r.Bool("enabled"), Quick = r.Bool("quick"), CustomerRequired = r.Bool("customer_required"),
            ChangeAllowed = r.Bool("change_allowed"), MarkAsPaid = r.Bool("mark_paid"), Shortcut = r.Text("shortcut"),
        }, enabledOnly, PointsOn);

    /// <summary>The one behind F12.</summary>
    public PaymentType? QuickPayment => PaymentTypes(true).FirstOrDefault(p => p.Quick);

    public void SavePaymentType(PaymentType p)
    {
        p.Name = Need(p.Name, "Enter the payment type's name.");
        if (p.IsPoints) (p.MarkAsPaid, p.ChangeAllowed, p.CustomerRequired, p.Quick) = (true, false, true, false);
        if (!p.MarkAsPaid) p.CustomerRequired = true;
        _db.InTransaction(() =>
        {
            NoTwin("payment_type", p.Id, p.Name, "This payment type is already on the list.");
            var (isNew, before) = (p.Id == 0, Was(p.Id, () => PaymentTypes(), x => x.Id));
            if (p.Quick) _db.Run("UPDATE payment_type SET quick = 0, shortcut = ''");
            p.Shortcut = p.Quick ? "F12" : "";
            if (p.Id == 0) p.Id = _db.Insert("INSERT INTO payment_type (name) VALUES ($1)", p.Name);
            _db.Run("UPDATE payment_type SET name=$2, code=$3, position=$4, enabled=$5, quick=$6, customer_required=$7, " +
                    "change_allowed=$8, mark_paid=$9, shortcut=$10 WHERE id=$1", p.Id, p.Name, p.Code, p.Position, p.Enabled, p.Quick,
                p.CustomerRequired, p.ChangeAllowed, p.MarkAsPaid, p.Shortcut);
            if (_db.Scalar("SELECT COUNT(*) FROM payment_type WHERE enabled = 1 AND code <> 'POINTS'") == 0)
                throw new ShopException("Keep at least one payment type switched on.");
            Changed("Lists", "Payment type", isNew, before, p, Facts);
            return 0;
        });
    }

    // --------------------------------------------------------------- customers

    public List<Customer> Customers(string search = "", bool enabledOnly = false) => _db.Query(
        "SELECT * FROM customer WHERE deleted = 0 AND (enabled = 1 OR $1 = 0) AND ($2 = '' OR name LIKE $3 ESCAPE '\\' OR phone LIKE $3 ESCAPE '\\' " +
        "OR code LIKE $3 ESCAPE '\\' OR ($2 <> '' AND card = $2) OR tax_number LIKE $3 ESCAPE '\\') ORDER BY name", ReadCustomer, enabledOnly, search.Trim(), Like(search));

    public Customer? CustomerById(long id) => _db.Query("SELECT * FROM customer WHERE id = $1", ReadCustomer, id).FirstOrDefault();

    static Customer ReadCustomer(Db.Row r) => new()
    {
        Id = r.Long("id"), Code = r.Text("code"), Name = r.Text("name"), TaxNumber = r.Text("tax_number"), Phone = r.Text("phone"),
        Email = r.Text("email"), Address = r.Text("address"), DiscountPercent = r.Long("discount"), TaxExempt = r.Bool("tax_exempt"),
        IsCustomer = r.Bool("is_customer"), IsSupplier = r.Bool("is_supplier"), Enabled = r.Bool("enabled"),
        PriceListId = r.LongOrNull("price_list_id"), Card = r.Text("card"),
    };

    public long SaveCustomer(Customer c)
    {
        c.Name = Need(c.Name, "Enter the customer's name.");
        if (c.DiscountPercent is < 0 or > 10000) throw new ShopException("The discount must be between 0 and 100%.");
        if (!c.IsCustomer && !c.IsSupplier) throw new ShopException("Choose customer, supplier or both.");
        if (c.Phone.Trim() != "" && _db.Scalar("SELECT COUNT(*) FROM customer WHERE phone = $1 AND id <> $2 AND deleted = 0", c.Phone.Trim(), c.Id) > 0)
            throw new ShopException("Another customer already has this phone number.");
        c.Card = c.Card.Trim();
        if (c.Card != "" && _db.Scalar("SELECT COUNT(*) FROM customer WHERE card = $1 AND id <> $2 AND deleted = 0", c.Card, c.Id) > 0) throw new ShopException("Another customer already has this card.");
        if (c.Card != "" && _db.Scalar("SELECT COUNT(*) FROM barcode WHERE value = $1", c.Card) > 0) throw new ShopException("This number is the barcode of a product.");
        var (isNew, before) = (c.Id == 0, _quiet > 0 || c.Id == 0 ? null : CustomerById(c.Id));
        if (c.Id == 0) c.Id = _db.Insert("INSERT INTO customer (name) VALUES ($1)", c.Name);
        _db.Run("UPDATE customer SET code=$2, name=$3, tax_number=$4, phone=$5, email=$6, address=$7, discount=$8, tax_exempt=$9, " +
                "is_customer=$10, is_supplier=$11, enabled=$12, price_list_id=$13, card=$14 WHERE id=$1", c.Id, c.Code.Trim(), c.Name, c.TaxNumber.Trim(), c.Phone.Trim(),
            c.Email.Trim(), c.Address.Trim(), c.DiscountPercent, c.TaxExempt, c.IsCustomer, c.IsSupplier, c.Enabled, c.PriceListId, c.Card);
        if (_quiet == 0) Changed("Customers & suppliers", c.IsSupplier && !c.IsCustomer ? "Supplier" : "Customer", isNew, before, CustomerById(c.Id)!, Facts);
        return c.Id;
    }

    /// <summary>The customer or supplier leaves every list; past bills and purchases keep them. Not while money is still owed, either way.</summary>
    public void DeleteCustomer(Customer c) => _db.InTransaction(() =>
    {
        if (_db.Scalar("SELECT COUNT(*) FROM pos_order WHERE customer_id = $1", c.Id) > 0) throw new ShopException($"{c.Name} is on a sale that is still on hold. Finish that sale first.");
        if (Unpaid().Where(d => d.CustomerId == c.Id).Sum(d => d.Owed) is > 0 and var owes) throw new ShopException($"{c.Name} still owes {Money.Format(owes)}. Settle that first.");
        if (SupplierDocuments(c.Id).Sum(d => d.Left) is not 0 and var left) throw new ShopException(left > 0 ? $"You still owe {c.Name} {Money.Format(left)}. Settle that first." : $"{c.Name} still has to give back {Money.Format(-left)}. Settle that first.");
        _db.Run("UPDATE customer SET deleted = 1, enabled = 0 WHERE id = $1", c.Id);
        _db.Run("UPDATE product SET supplier_id = NULL WHERE supplier_id = $1", c.Id);
        Note("Customers & suppliers", c.IsSupplier && !c.IsCustomer ? "Supplier deleted" : "Customer deleted", c.Phone == "" ? c.Name : $"{c.Name}, {c.Phone}");
        return 0;
    });

    // ---------------------------------------------------------- product groups

    public List<ProductGroup> Groups() => _db.Query("SELECT * FROM product_group WHERE deleted = 0 ORDER BY name",
        r => new ProductGroup { Id = r.Long("id"), Name = r.Text("name"), ParentId = r.LongOrNull("parent_id"), Color = r.Text("color"), Kitchen = r.Bool("kitchen") });

    public long SaveGroup(ProductGroup g)
    {
        g.Name = Need(g.Name, "Enter the group's name.");
        var all = Groups();
        if (all.Any(o => o.Id != g.Id && o.ParentId == g.ParentId && o.Name.Equals(g.Name, StringComparison.CurrentCultureIgnoreCase)))
            throw new ShopException("There is already a group with this name here.");
        for (var p = g.ParentId; p != null; p = all.FirstOrDefault(o => o.Id == p)?.ParentId)
            if (p == g.Id && g.Id != 0) throw new ShopException("A group cannot be inside itself.");
        var (isNew, before) = (g.Id == 0, all.FirstOrDefault(o => o.Id == g.Id));
        if (g.Id == 0) g.Id = _db.Insert("INSERT INTO product_group (name, parent_id, color, kitchen) VALUES ($1,$2,$3,$4)", g.Name, g.ParentId, g.Color, g.Kitchen);
        else _db.Run("UPDATE product_group SET name=$2, parent_id=$3, color=$4, kitchen=$5 WHERE id=$1", g.Id, g.Name, g.ParentId, g.Color, g.Kitchen);
        Changed("Products", "Group", isNew, before, g, x => Facts(x, all));
        return g.Id;
    }

    public void DeleteGroup(ProductGroup g)
    {
        if (_db.Scalar("SELECT COUNT(*) FROM product WHERE group_id = $1 AND deleted = 0", g.Id) > 0
            || _db.Scalar("SELECT COUNT(*) FROM product_group WHERE parent_id = $1 AND deleted = 0", g.Id) > 0)
            throw new ShopException("This group is not empty. Move its products and groups out first.");
        _db.Run("UPDATE product_group SET deleted = 1 WHERE id = $1", g.Id);
        Note("Products", "Group deleted", g.Name);
    }

    // ---------------------------------------------------------------- products

    public List<Product> Products(bool enabledOnly = false) => ReadProducts("p.deleted = 0 AND (p.enabled = 1 OR $1 = 0)", enabledOnly);

    public Product? ProductByBarcode(string code) => ScanCode.Ways(code).Select(w =>
        ReadProducts("p.deleted = 0 AND p.enabled = 1 AND p.id = (SELECT product_id FROM barcode WHERE value = $1 COLLATE NOCASE)", w).FirstOrDefault()).FirstOrDefault(p => p != null)
        ?? (ScanCode.Bare(ScanCode.Clean(code)) is { } bare ? ReadProducts("p.deleted = 0 AND p.enabled = 1 AND p.id IN (SELECT product_id FROM barcode WHERE LTRIM(value, '0') = $1)", bare).FirstOrDefault() : null);

    /// <summary>A product that is on the list already under nearly the same name: one letter more, less or different, and the same numbers in it.</summary>
    public Product? SameName(string name)
    {
        static string Plain(string s) => string.Concat(s.Where(char.IsLetterOrDigit)).ToUpperInvariant();
        static string Digits(string s) => string.Concat(s.Where(char.IsDigit));
        static bool Near(string a, string b)
        {
            if (a == b) return true;
            if (Math.Min(a.Length, b.Length) < 10 || Math.Abs(a.Length - b.Length) > 1 || Digits(a) != Digits(b)) return false;
            var i = 0;
            while (i < Math.Min(a.Length, b.Length) && a[i] == b[i]) i++;
            return a.Length == b.Length ? a[(i + 1)..] == b[(i + 1)..] : a.Length > b.Length ? a[(i + 1)..] == b[i..] : a[i..] == b[(i + 1)..];
        }
        var mine = Plain(name);
        if (mine == "") return null;
        var all = Products().Select(p => (P: p, Name: Plain(p.Name))).ToList();
        return all.FirstOrDefault(x => x.Name == mine).P ?? all.FirstOrDefault(x => Near(x.Name, mine)).P;
    }

    /// <summary>One more barcode on a product that is on the list already. Everything else about it stays as it is.</summary>
    public void AddBarcode(long productId, string code)
    {
        var p = Products().FirstOrDefault(x => x.Id == productId) ?? throw new ShopException("This product is no longer on the list.");
        if (code.Trim() == "" || p.AllBarcodes.Contains(code.Trim())) return;
        p.Barcodes.Add(code.Trim());
        SaveProduct(p);
    }

    List<Product> ReadProducts(string where, params object?[] args)
    {
        var list = _db.Query("SELECT p.*, g.name AS group_name, u.name AS unit_name, u.allow_fraction FROM product p " +
            "LEFT JOIN product_group g ON g.id = p.group_id LEFT JOIN unit u ON u.id = p.unit_id WHERE " + where + " ORDER BY p.name",
            r => new Product
            {
                Id = r.Long("id"), Name = r.Text("name"), Code = r.Text("code"), GroupId = r.LongOrNull("group_id"), GroupName = r.Text("group_name"),
                UnitId = r.LongOrNull("unit_id"), UnitName = r.Text("unit_name"), AllowFraction = r.Bool("allow_fraction"), Price = r.Long("price"),
                Cost = r.Long("cost"), TaxIncluded = r.Bool("tax_included"), PriceChangeAllowed = r.Bool("price_change"),
                UseDefaultQuantity = r.Bool("default_qty"), IsService = r.Bool("is_service"), Enabled = r.Bool("enabled"), Color = r.Text("color"),
                LowStock = r.Long("low_stock"), OrderQty = r.Long("order_qty"), SupplierId = r.LongOrNull("supplier_id"), Description = r.Text("description"), CreatedAt = r.Time("created_at"), UpdatedAt = r.Time("updated_at"),
                MinAge = r.Int("min_age"), Favourite = r.Bool("favourite"),
            }, args);
        var byId = list.ToDictionary(p => p.Id);
        _db.Query("SELECT product_id, value FROM barcode WHERE pack_id IS NULL ORDER BY value", r => (Id: r.Long("product_id"), V: r.Text("value")))
            .ForEach(b => { if (byId.TryGetValue(b.Id, out var p)) p.Barcodes.Add(b.V); });
        _db.Query("SELECT k.*, u.name, b.value FROM product_pack k JOIN unit u ON u.id = k.unit_id LEFT JOIN barcode b ON b.pack_id = k.id ORDER BY k.contains, k.id", r =>
            (Id: r.Long("product_id"), V: new ProductPack { UnitId = r.Long("unit_id"), UnitName = r.Text("name"), Contains = r.Long("contains"), Price = r.Long("price"), Barcode = r.Text("value") }))
            .ForEach(k => { if (byId.TryGetValue(k.Id, out var p)) p.Packs.Add(k.V); });
        _db.Query("SELECT product_id, text FROM product_comment ORDER BY id", r => (Id: r.Long("product_id"), V: r.Text("text")))
            .ForEach(c => { if (byId.TryGetValue(c.Id, out var p)) p.Comments.Add(c.V); });
        _db.Query("SELECT x.*, p.name, p.cost, COALESCE(u.name, '') AS unit, COALESCE(u.allow_fraction, 0) AS part FROM product_part x JOIN product p ON p.id = x.part_id LEFT JOIN unit u ON u.id = p.unit_id ORDER BY p.name", r =>
            (Id: r.Long("product_id"), V: new ProductPart { ProductId = r.Long("part_id"), Name = r.Text("name"), Unit = r.Text("unit"), AllowFraction = r.Bool("part"), Qty = r.Long("qty"), Cost = r.Long("cost") }))
            .ForEach(x => { if (byId.TryGetValue(x.Id, out var p)) p.Parts.Add(x.V); });
        foreach (var p in list.Where(p => p.IsDeal)) p.Cost = p.Parts.Sum(x => Money.Times(x.Cost, x.Qty)); // a deal costs what is in it
        _db.Query("SELECT pt.product_id, t.* FROM product_tax pt JOIN tax t ON t.id = pt.tax_id WHERE t.enabled = 1 ORDER BY t.name",
            r => (P: r.Long("product_id"), Id: r.Long("id"), Rate: r.Long("rate"), Name: r.Text("name"))).ForEach(t =>
        {
            if (!byId.TryGetValue(t.P, out var p)) return;
            p.TaxIds.Add(t.Id); p.TaxRate += t.Rate;
            p.TaxText = p.TaxText == "" ? t.Name : $"{p.TaxText}, {t.Name}";
        });
        return list;
    }

    public long SaveProduct(Product p) => _db.InTransaction(() =>
    {
        p.Name = Need(p.Name, "Enter the product's name.");
        p.Code = p.Code.Trim();
        if (p.Price < 0 || p.Cost < 0) throw new ShopException("Prices cannot be below zero.");
        if (p.Code != "" && _db.Scalar("SELECT COUNT(*) FROM product WHERE code = $1 AND id <> $2 AND deleted = 0", p.Code, p.Id) > 0)
            throw new ShopException($"Another product already has the code \"{p.Code}\".");
        var codes = p.Barcodes.Select(b => b.Trim()).Where(b => b != "").Distinct().ToList();
        CheckPacks(p);
        CheckParts(p);
        if (p.LowStock < 0 || p.OrderQty < 0) throw new ShopException("Quantities cannot be below zero.");
        if (p.MinAge is < 0 or > 99) throw new ShopException("Enter an age from 0 to 99.");
        var all = codes.Concat(p.Packs.Select(k => k.Barcode).Where(b => b != "")).ToList();
        if (all.GroupBy(b => b).FirstOrDefault(g => g.Count() > 1) is { } twice) throw new ShopException($"The barcode \"{twice.Key}\" is used twice on this product. A pack needs its own.");
        foreach (var b in all)
            if (_db.Scalar("SELECT COUNT(*) FROM barcode WHERE value = $1 AND product_id <> $2", b, p.Id) > 0)
                throw new ShopException($"Another product already has the barcode \"{b}\".");
        // 10 "Carton" must not silently become 10 "Piece".
        if (p.Id != 0 && _db.Scalar("SELECT COUNT(*) FROM product WHERE id = $1 AND unit_id IS NOT NULL AND unit_id IS NOT $2", p.Id, p.UnitId) > 0 && StockOf(p.Id) is not 0 and var left)
            throw new ShopException($"{Money.FormatQty(left)} are in stock in the old unit. Count this product to 0 first, change the unit, then count it again in the new one.");
        var (isNew, before) = (p.Id == 0, _quiet > 0 || p.Id == 0 ? null : ReadProducts("p.id = $1", p.Id).FirstOrDefault());
        if (p.Id == 0)
            p.Id = _db.Insert("INSERT INTO product (name, price, created_at, updated_at) VALUES ($1,$2,$3,$3)", p.Name, p.Price, Now);
        _db.Run("UPDATE product SET name=$2, code=$3, group_id=$4, unit_id=$5, price=$6, cost=$7, tax_included=$8, price_change=$9, " +
                "default_qty=$10, is_service=$11, enabled=$12, color=$13, description=$14, updated_at=$15, low_stock=$16, min_age=$17, favourite=$18, order_qty=$19, supplier_id=$20 WHERE id=$1", p.Id, p.Name, p.Code,
            p.GroupId, p.UnitId, p.Price, p.Cost, p.TaxIncluded, p.PriceChangeAllowed, p.UseDefaultQuantity, p.IsService, p.Enabled,
            p.Color, p.Description.Trim(), Now, p.LowStock, p.MinAge, p.Favourite, p.OrderQty, p.SupplierId);
        _db.Run("DELETE FROM product_part WHERE product_id = $1", p.Id); // sold deals keep what was in them
        foreach (var x in p.Parts) _db.Run("INSERT INTO product_part (product_id, part_id, qty) VALUES ($1,$2,$3)", p.Id, x.ProductId, x.Qty);
        _db.Run("DELETE FROM barcode WHERE product_id = $1", p.Id);
        _db.Run("DELETE FROM product_pack WHERE product_id = $1", p.Id); // sold lines keep the size they were sold with
        _db.Run("DELETE FROM product_tax WHERE product_id = $1", p.Id);
        _db.Run("DELETE FROM product_comment WHERE product_id = $1", p.Id);
        foreach (var b in codes) _db.Run("INSERT INTO barcode (value, product_id) VALUES ($1,$2)", b, p.Id);
        foreach (var k in p.Packs)
        {
            var id = _db.Insert("INSERT INTO product_pack (product_id, unit_id, contains, price) VALUES ($1,$2,$3,$4)", p.Id, k.UnitId, k.Contains, k.Price);
            if (k.Barcode != "") _db.Run("INSERT INTO barcode (value, product_id, pack_id) VALUES ($1,$2,$3)", k.Barcode, p.Id, id);
        }
        foreach (var t in p.TaxIds.Distinct()) _db.Run("INSERT INTO product_tax (product_id, tax_id) VALUES ($1,$2)", p.Id, t);
        foreach (var c in p.Comments.Select(c => c.Trim()).Where(c => c != "").Distinct())
            _db.Run("INSERT INTO product_comment (product_id, text) VALUES ($1,$2)", p.Id, c);
        if (_quiet == 0) Changed("Products", "Product", isNew, before, ReadProducts("p.id = $1", p.Id).First(), Facts);
        return p.Id;
    });

    void CheckPacks(Product p)
    {
        foreach (var k in p.Packs)
        {
            k.Barcode = k.Barcode.Trim();
            var unit = Units().FirstOrDefault(u => u.Id == k.UnitId) ?? throw new ShopException("Choose what the pack is: carton, box, tray…");
            k.UnitName = unit.Name;
            if (k.Contains <= Money.One) throw new ShopException($"Enter how many are in one {unit.Name}. It must be more than 1.");
            if (!p.AllowFraction && k.Contains % Money.One != 0) throw new ShopException($"A {unit.Name} of {p.Name} holds a whole number.");
            if (k.Price < 0) throw new ShopException("Prices cannot be below zero.");
        }
        if (p.Packs.GroupBy(k => (k.UnitId, k.Contains)).FirstOrDefault(g => g.Count() > 1) is { } same) throw new ShopException($"{same.First().Label} is on the list twice.");
    }

    /// <summary>The product leaves every list; past sales keep it.</summary>
    public void DeleteProduct(Product p) => _db.InTransaction(() =>
    {
        if (UsedIn(p.Id) is { Length: > 0 } deal) throw new ShopException($"{p.Name} is inside the deal \"{deal}\". Take it out of the deal first.");
        _db.Run("UPDATE product SET deleted = 1, updated_at = $2 WHERE id = $1", p.Id, Now);
        Note("Products", "Product deleted", $"{p.Name} (code {p.Code}) · sale price {Money.Format(p.Price)} · in stock {Money.FormatQty(p.IsService ? 0 : StockOf(p.Id))}");
        return _db.Run("DELETE FROM barcode WHERE product_id = $1", p.Id);
    });

    public string NextProductCode() =>
        (_db.Scalar("SELECT COALESCE(MAX(CAST(code AS INTEGER)), 0) FROM product WHERE code <> '' AND code NOT GLOB '*[^0-9]*' AND LENGTH(code) < 9") + 1).ToString();

    /// <summary>An in-shop EAN-13 (starts with 2) that no product has yet.</summary>
    public string NewBarcode()
    {
        while (true)
        {
            var s = "2" + string.Concat(Enumerable.Range(0, 11).Select(_ => RandomNumberGenerator.GetInt32(10)));
            var sum = s.Select((c, i) => (c - '0') * (i % 2 == 0 ? 1 : 3)).Sum();
            s += (10 - sum % 10) % 10;
            if (_db.Scalar("SELECT COUNT(*) FROM barcode WHERE value = $1", s) == 0) return s;
        }
    }

    /// <summary>The goods to try the program with; see <see cref="AddSampleProducts"/>.</summary>
    static readonly (string Group, string Color, (string Name, int Rs, int Cost, string Unit)[] Items)[] Samples =
    [
        ("Cold drinks", "#1F6F8B", [("Cola 345 ml", 80, 66, "Bottle"), ("Cola 1.5 litre", 180, 152, "Bottle"), ("Orange juice 200 ml", 60, 48, "Pack"), ("Mineral water 500 ml", 50, 36, "Bottle"), ("Energy drink", 220, 180, "Can")]),
        ("Snacks", "#B5532A", [("Potato chips 40 g", 60, 48, "Pack"), ("Salted peanuts", 50, 38, "Pack"), ("Chocolate bar", 120, 96, "Piece"), ("Cream biscuits", 40, 32, "Pack"), ("Instant noodles", 70, 57, "Pack"), ("Toffee", 5, 4, "Piece")]),
        ("Dairy", "#4C6FA5", [("Milk 1 litre", 290, 262, "Pack"), ("Yogurt 400 g", 180, 154, "Pack"), ("Eggs", 340, 310, "Dozen")]),
        ("Grocery", "#4C7A3D", [("Basmati rice", 360, 310, "Kg"), ("Sugar", 150, 138, "Kg"), ("Cooking oil 1 litre", 560, 515, "Bottle"), ("Tea 190 g", 480, 432, "Pack"), ("Ghee 1 kg", 620, 560, "Pack"), ("Ghee 2.5 kg", 1500, 1380, "Can")]),
        ("Household", "#7A5C1E", [("Dish soap", 110, 88, "Piece"), ("Tissue box", 160, 128, "Box"), ("Washing powder 1 kg", 520, 455, "Pack")]),
    ];

    const string SampleMark = "SAMPLE";

    /// <summary>The sample goods that are still on the list as they came: on the sample purchase and never renamed.</summary>
    public List<Product> SampleProducts()
    {
        var came = _db.Query("SELECT DISTINCT i.product_id AS id FROM stock_doc_item i JOIN stock_doc d ON d.id = i.doc_id WHERE d.reference = $1 AND d.kind = $2", r => r.Long("id"), SampleMark, StockKind.Purchase).ToHashSet();
        if (came.Count == 0) return [];
        var names = Samples.SelectMany(g => g.Items).Select(i => i.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Products().Where(p => came.Contains(p.Id) && names.Contains(p.Name)).ToList();
    }

    /// <summary>
    /// The shop's real goods have come: the sample ones leave every list, and so do their groups when nothing else is in them.
    /// Bills and stock papers made with them stay as they are. One that the shop put inside a deal of its own stays.
    /// </summary>
    public int RemoveSampleProducts() => _db.InTransaction(() =>
    {
        var gone = SampleProducts().Where(p => UsedIn(p.Id) == "").ToList();
        if (gone.Count == 0) return 0;
        Quietly(() =>
        {
            gone.ForEach(DeleteProduct);
            foreach (var g in Groups().Where(g => Samples.Any(s => s.Group.Equals(g.Name, StringComparison.OrdinalIgnoreCase))))
                try { DeleteGroup(g); } catch (ShopException) { } // the shop keeps its own goods in it
            return 0;
        });
        Note("Products", "Sample products taken off the list", $"{gone.Count} products");
        return gone.Count;
    });

    /// <summary>A few shelves of goods with barcodes and stock, to try the program with.</summary>
    public void AddSampleProducts() => _db.InTransaction(() =>
    {
        Quietly(AddSamples);
        Note("Products", "Sample products added");
        return 0;
    });

    int AddSamples()
    {
        if (_db.Scalar("SELECT COUNT(*) FROM product WHERE deleted = 0") > 0) throw new ShopException("There are products already.");
        var unit = Units().ToDictionary(u => u.Name, u => u.Id);
        var code = int.Parse(NextProductCode());
        foreach (var (name, color, items) in Samples)
        {
            var g = Groups().FirstOrDefault(x => x.Name == name)?.Id ?? SaveGroup(new() { Name = name, Color = color });
            foreach (var i in items)
                SaveProduct(new()
                {
                    Name = i.Name, Code = (code++).ToString(), GroupId = g, UnitId = unit.TryGetValue(i.Unit, out var u) ? u : null, Price = i.Rs * 100L, Cost = i.Cost * 100L,
                    Color = color, Barcodes = [NewBarcode()], LowStock = 5 * Money.One, UseDefaultQuantity = i.Unit != "Kg",
                });
        }
        // The same word, different sizes: that is why packs belong to a product.
        void Packs(string name, params (string Unit, int Size, int Rs)[] packs)
        {
            var p = Products().First(x => x.Name == name);
            p.Packs = packs.Select(k => new ProductPack { UnitId = unit[k.Unit], Contains = k.Size * Money.One, Price = k.Rs * 100L, Barcode = NewBarcode() }).ToList();
            SaveProduct(p);
        }
        Packs("Toffee", ("Box", 50, 230), ("Carton", 600, 2650));
        Packs("Ghee 1 kg", ("Carton", 12, 7300));
        Packs("Ghee 2.5 kg", ("Carton", 6, 8850));
        Packs("Cola 345 ml", ("Tray", 12, 930), ("Carton", 24, 1840));
        var supplier = new Customer { Name = "Sample supplier", IsCustomer = false, IsSupplier = true };
        SaveCustomer(supplier);
        SaveStock(StockKind.Purchase, Products().Select(p => new StockLine { Product = p, Qty = 24 * Money.One, Cost = p.Cost }).ToList(), supplier, SampleMark);
        return 0;
    }

    // ------------------------------------------------------------------ helpers

    static string Need(string? text, string message) =>
        string.IsNullOrWhiteSpace(text) ? throw new ShopException(message) : text.Trim();

    void NoTwin(string table, long id, string name, string message)
    {
        if (_db.Scalar($"SELECT COUNT(*) FROM {table} WHERE name = $1 AND id <> $2", name, id) > 0) throw new ShopException(message);
    }

    static string Like(string s) => "%" + s.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
}
