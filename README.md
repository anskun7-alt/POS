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
| **Dark and light on the home screen,** in the middle of a sale | Has six colour schemes, chosen in its settings |

### Where Aronium does more
More languages, e-mail, several warehouses, fiscal printers, product pictures, A4 invoices and quotations, and finer rights for each user.

## What else is in it
- **Selling:** scan or search, discounts, customers, hold a sale, split payments, credit, refunds, voids, cash in and out, end of day.
- **Prices:** offers (percent off, fixed price, buy some get some free) with dates, hours and week days; price lists; loyalty points.
- **Stock:** purchases, returns to suppliers, losses, counts, expiry dates, what to buy, and what came in and went out in any period.
- **Money:** profit by product and by day, what customers owe, what you owe suppliers with part payments and a day to pay by.
- **Reports** for any dates, on a page or the receipt roll, as PDF or Excel.
- **People:** manager and cashiers with a PIN; discounts, prices, voids, refunds and the drawer can each need the manager.
- **Takeaway and dine in:** takeaway is on and dine in is off at first. The choice shows only when both are on. Tables come with dine in.
- **Equipment:** receipt printer (80 and 58 mm), cash drawer, kitchen ticket, second screen for the customer, weight labels, price tags.
- **Your shop's name and logo** on receipts (Management › My company).
- **Backup,** and bringing one back after showing what is inside.

| Management | Products |
|---|---|
| ![Dashboard](docs/pictures/dashboard.png) | ![Packs of a product](docs/pictures/packs.png) |
| ![Profit](docs/pictures/profit.png) | ![Offers](docs/pictures/offers.png) |

## Keys
F2 discount · F3 search · F4 quantity · F6 price check · F7 transfer · F8 new sale · F9 hold · F10 pay · F11 drawer · F12 quick cash · Del remove · Esc back

## Not ready yet
- One computer, one shop: several tills cannot share their data yet. A shared online part is planned.
- Not yet tried with a real scanner, receipt printer, kitchen printer, cash drawer, scale or second screen, nor with a real WhatsApp chat.
- Missing so far: tax by rate, purchases by product, importing customers, product pictures, A4 invoices and quotations.

## Build it
Needs Windows 10 or 11 (64-bit) and the [.NET 10 SDK](https://dotnet.microsoft.com/download).

| What | How |
|---|---|
| Run it | `dotnet run --project CornerTill.Pos` |
| Tests | `dotnet test CornerTill.Tests` |
| One finished file, nothing to install | `publish.ps1` makes `CornerTill-ready\CornerTill.exe` and checks that it runs |
| Pictures of every screen, with made-up data | `shots.ps1` |

At the first start there is a manager without a PIN. Set one in Management › Users & security.

The data is in `%APPDATA%\CornerTill\POS\cornertill.db` (SQLite). `CORNERTILL_DATA` points it at another file.

## Rules in the code
- `CornerTill.Core` holds all shop rules and data and knows nothing about Windows. Screens never write data themselves.
- Money is whole paisa, quantity is thousandths, percent is hundredths. Never `float` or `double`.
- Finished sales and stock papers are never changed or deleted. A mistake is put right with a refund or a new paper.
- The database only gets new numbered steps (`Db.cs`). A step that has been used is never edited.
- No fixed or hidden passwords.
