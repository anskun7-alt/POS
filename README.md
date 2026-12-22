<img src="docs/icon.png" width="72" alt="">

# CornerTill

A till (point of sale) for small shops, on Windows. Scan, take the money, print the receipt, and always know what is in
stock, what it earned and who owes what. It works without internet and keeps its data on your own computer.

| Dark | Light |
|---|---|
| ![Sale screen, dark](docs/pictures/sale_dark.png) | ![Sale screen, light](docs/pictures/sale_light.png) |

**Dark or light, at any time:** the button at the top of the home (sale) screen switches the look with one touch. The same button
is on the sign-in screen and on the management, settings and list screens. The sale you are in the middle of stays as it is.

## Where it comes from
CornerTill is inspired by [Aronium](https://www.aronium.com): the screens are arranged in a way that people who know Aronium will
recognise. The code, icons and pictures here are our own; nothing of Aronium's is in it. CornerTill is not made by, connected
with or approved by Aronium, and the name Aronium belongs to its owner.

## What CornerTill has that we did not find in Aronium
Compared with **Aronium Lite 1.52.2** in December 2026. Other editions, add-ons and later versions may differ. If something here is
wrong, please open an issue and it will be corrected.

| In CornerTill | In Aronium Lite 1.52.2 |
|---|---|
| **Packs for each product:** "Carton = 48" with its own price and barcode, several for one product. Stock stays in single pieces. | One unit for a product; no packs found |
| **Simple screen for the cashier:** + and − on every line, the products that sell most as buttons, one big Pay button. One switch brings back all the buttons. | Not found |
| **One touch for the note the customer gives:** finishes the sale and shows the change | Not found |
| **Price check** that does not touch the sale | Not found |
| **Deals you make yourself:** several products at one price, each taken off the stock | Can hold grouped items in a sale, but we found no screen to make them |
| **Receipt on WhatsApp:** opens the chat with the message written and the PDF ready to paste | Not found (it can send e-mail) |
| **Refund without the receipt number:** find the bill by customer, phone or product | Asks for the receipt number |
| **Returned goods that are spoiled, expired or damaged** stay out of stock and get a loss paper by themselves | Returned goods go back into stock |
| **Reasons for lost goods,** with a report for each product and reason | A loss paper, but no list of reasons found |
| **A paper to sign for the shop** with refunds and credit sales, beside the customer's copy | A number of equal copies |
| **Unit of measurement from a list** | Typed by hand |
| **Type in the list:** quantity and price on the sale, and price, cost and stock in the product list | Not found |
| **Every cashier's own quick buttons,** from the stock list, with Ctrl + 1 to 9 | Products marked as featured, the same for everyone |
| **Scanner test:** shows what the scanner sends and what to set when it is wrong | Not found |
| **The sale on the screen comes back after a power cut** | Not found |
| **Dark and light on the home screen,** in the middle of a sale | Has six colour schemes, chosen in its settings |

### Where Aronium does more
More languages, e-mail, several warehouses, fiscal printers, and finer rights for each user.

## What else is in it
- **Three sale screens,** changed at any time with the Layout button: Classic (every button, the way Aronium users know it; the till starts with it), Simple and Product tiles. Each cashier has their own choice, and is asked once if they are sure.
- **Receipt numbers the shop chooses:** the date and a daily counter (`1712260001`), other ready patterns from a list, or your own. Only a manager can change it.
- **A tour on the real screen** at the first start, and guides in the program (F1).
- **Dashboard** for a day, week, month or year, each compared with the period before.
- **On hold:** give a waiting sale a name, find it again, look inside, go on or take the money. The Simple screen shows the last one or two beside the sale.
- **Scanner:** barcodes, QR and GS1 codes, weight labels, loyalty cards and receipts, wherever the cursor is.
- **Number pad and on-screen keyboard** stay closed until somebody opens them. The keyboard has capitals, signs and cursor keys.
- **A barcode nobody knows** asks which product it is: choose it from the list and the barcode is remembered, or add a new product with the barcode in it. Either way it goes on the sale.
- **Selling:** scan or search, discounts, customers, hold a sale, split payments, credit, refunds, voids, cash in and out, end of day.
- **Prices:** offers (percent off, fixed price, buy some get some free) with dates, hours and week days; price lists; loyalty points.
- **Stock:** purchases, returns to suppliers, losses, counts, expiry dates, what to buy, and what came in and went out in any period.
- **Money:** profit by product and by day, what customers owe, what you owe suppliers with part payments and a day to pay by.
- **Reports** for any dates, on a page or the receipt roll, as PDF or Excel, including tax by rate and purchases by product.
- **A4 invoices and quotations:** any bill as a full-page invoice or credit note; a quotation keeps its prices, takes nothing from stock, and goes back to the till when the customer comes back. Print, PDF or WhatsApp.
- **Product pictures** on the tiles, kept in the shop's data so a backup carries them.
- **Customers from Excel:** import and export as a .csv file; the same person is updated, not added twice.
- **People:** manager and cashiers with a PIN. A cashier may add products, customers and suppliers; what else they do alone is chosen one by one, and the rest asks for a manager's PIN at that moment. Deleting always does.
- **Audit trail:** who changed what and when, before and after, and which manager allowed it. Lines are only ever added.
- **Products from a file:** .csv in our own form, or the product list exported by Aronium as it is.
- **Takeaway and dine in:** takeaway is on and dine in is off at first. The choice shows only when both are on. Tables come with dine in.
- **Equipment:** receipt printer (80 and 58 mm), cash drawer, kitchen ticket, second screen for the customer, weight labels, price tags.
- **Your shop's name and logo** on receipts (Management › My company).
- **Backup** every day by itself or by hand, and bringing one back after showing what is inside.

| Management | Products |
|---|---|
| ![Dashboard](docs/pictures/dashboard.png) | ![Packs of a product](docs/pictures/packs.png) |
| ![Profit](docs/pictures/profit.png) | ![Offers](docs/pictures/offers.png) |

## Keys
+ and − one more or less · 5 * five of the next product · Ctrl + 1 to 9 quick buttons · F1 help · F2 discount · F3 search · F4 quantity · F5 on hold · F6 price check · F7 move items · F8 new sale · F9 hold · F10 pay · F11 drawer · F12 quick cash · Del remove · Esc back

## Guides
[The whole guide](docs/CornerTill%20guide.pdf) · [Scanner](docs/Scanner%20guide.pdf) · [Keys](docs/Keys.pdf). The same texts are in the program (F1). `python tools/guides.py` makes the PDFs from `docs/guide`.

## Not ready yet
- One computer, one shop: several tills cannot share their data yet. A shared online part is planned.
- Not yet tried with a real scanner, receipt printer, kitchen printer, cash drawer, scale or second screen, nor with a real WhatsApp chat.

## Build it
Needs Windows 10 or 11 (64-bit) and the [.NET 10 SDK](https://dotnet.microsoft.com/download).

| What | How |
|---|---|
| Run it | `dotnet run --project CornerTill.Pos` |
| Tests | `dotnet test CornerTill.Tests` |
| One finished file, nothing to install | `publish.ps1` makes `CornerTill-ready\CornerTill.exe` and checks that it runs |
| Pictures of every screen, with made-up data | `shots.ps1` |

A file `shop.json` beside the program sets it up for one shop at the first start: `{ "name": "…", "branch": "…", "address": "…", "phone": "…", "manager": "…", "logo": "logo.png", "billFormat": "ddmmyy0000", "products": "products.csv" }`. Everything in it can be changed later in the program. The products file is read once; the sample products make way for it.

At the first start there is a manager without a PIN. Set one in Management › Users & security.

The data is in `%APPDATA%\CornerTill\POS\cornertill.db` (SQLite). `CORNERTILL_DATA` points it at another file.

## Rules in the code
- `CornerTill.Core` holds all shop rules and data and knows nothing about Windows. Screens never write data themselves.
- Money is whole paisa, quantity is thousandths, percent is hundredths. Never `float` or `double`.
- Finished sales and stock papers are never changed or deleted. A mistake is put right with a refund or a new paper.
- The database only gets new numbered steps (`Db.cs`). A step that has been used is never edited.
- No fixed or hidden passwords.
