# The first day

Do these once. After that, only the guide **Selling** matters for most people.

## Set up the shop
1. Open **Menu**, **Management**, **My company**. Fill in the shop's name, address and phone, and choose the logo. This is what stands on every receipt.
2. Open **Users & security**. Choose the manager, press **Edit** and give it a PIN. Then give each cashier a name and a PIN.
3. Open **Menu**, **Settings**, **Receipt & printer**. Choose the receipt printer and the paper width, 80 or 58 mm, and print a test.
4. Open **Help** (`F1`) and press **Test the scanner**. Scan anything. It should say "Works".

![My company: what stands on every receipt](../pictures/company.png)

## Choose the receipt numbers
The first time a manager signs in, the till asks how the receipt numbers look. The usual one is the date and a counter that starts again every day: `1712260001` is the first receipt of 17-12-26. Choose another from the list, or **My own** and type a pattern:

| You type | It becomes |
|---|---|
| `ddmmyy0000` | 1712260001 |
| `ddmmyy000` | 171226001 |
| `INV-ddmmyy-000` | INV-171226-001 |
| `mmyy-00000` | 1226-00001, starting again each month |

Only a manager can change it later: Settings, **Receipt & printer**. Receipts that are already there keep their number.

## Put your products in
You can do it in three ways, and mix them:

- **One by one:** Management, Products, **New product**. A name and a price are enough.
- **While selling:** scan a product that is not known yet. The window for a new product opens with the barcode already in it. Type the name and the price, press **Save**, and it is on the sale. A cashier may do this too.
- **All at once from a file:** Management, Products, **Import**. Press **Export** first to get a file in the right form. The product list that Aronium exports is read as it is.

The sample products are only there to try the till. The till offers to take them out when you import your own.

## Say what is on the shelf
Type it as **opening stock** in the new product's Stock part, or later with Management, Documents, **Inventory count**: scan everything, type how many there are, save.

![The three sale screens](../pictures/layout.png)

## Choose the screen you like
The till starts with **Classic**, which has all buttons at once. Press **Layout** on the sale screen for another one: **Simple** has few big buttons, **Product tiles** is for a touch screen. The till then asks if you are sure you want to keep it, or go back to Classic. **Light** or **Dark** is the button beside it. Each person has their own choice.

## Keep your data safe
The till saves a copy of everything each day by itself and keeps the newest 30. Open Settings, **Data & backup**, and choose a USB stick that stays in the computer, or a OneDrive folder.

> A copy on the same disk does not help when the disk breaks.
