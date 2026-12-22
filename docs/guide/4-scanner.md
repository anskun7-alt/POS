# Barcode and QR scanner

## Which scanner
Any USB scanner that works as a **keyboard** (the booklet says "USB keyboard", "HID" or "plug and play"). No driver is needed. Scanners with a Bluetooth or wireless USB stick work too.

- To read **QR codes** and codes from a phone's screen it must be a **2D** scanner. A 1D scanner reads only the striped barcodes.

## Connect it
1. Plug it into the computer and wait for its beep.
2. Press `F1`, then **Test the scanner**, and scan any product.
3. It shows what came, what kind of code it is, and whether a product in your shop has it.

![The scanner test](../pictures/scanner.png)

## What you can scan on the sale screen
| You scan | What happens |
|---|---|
| A product | It goes on the sale |
| A carton or pack with its own barcode | The pack goes on the sale at the pack's price |
| A label from a scale | The product with its weight (switch it on in Settings, Stock) |
| A loyalty card | The customer is chosen |
| A receipt of yours | The refund of that bill opens |
| A code nobody knows | The till asks **Which product is this?** Is it on your list already? Type a part of its name, choose it and press **This is it**: it goes on the sale and its barcode is remembered (a cashier needs a manager's PIN for that). Is it new? Press **New product**. |

The codes EAN-13, EAN-8, UPC, Code 128, Code 39, QR and the GS1 codes with a date or weight all work, as far as your scanner reads them.

## You do not have to click first
The till can tell a scanner from a person, because a scanner types much faster. A scan goes to the sale wherever the cursor is, and it never ends up as an amount of money. After a sale you can scan the next customer's first product while the last receipt is still on the screen.

## A product has no barcode
Open the product in Management, Products, and press **Generate barcode**. Then choose the product and press **Price tags** to print labels.

## When it does not work
| What you see | What to do |
|---|---|
| Nothing happens | Open Notepad and scan. Nothing there either: the cable, the plug or the scanner is the cause. Try another USB socket. |
| It works in Notepad, not here | Click once on the till's window, then scan again. |
| Wrong letters or signs | The scanner is set to another keyboard language. Scan "US keyboard" from its booklet. |
| "Product not found", but you sell it | The product has no barcode, or another one. Choose it in **Which product is this?** once, and the till knows it from then on. |
| It scans, but waits for Enter | Scan "Add Enter" (also called "CR suffix") from the booklet. Codes of 8 characters and more work without it. |
| QR codes do nothing | It is a 1D scanner. QR codes need a 2D scanner. |
| Half of the code arrives | Scan "Restore factory defaults", then "USB keyboard", from the booklet. |

> Capitals on the keyboard (Caps Lock) do not matter for the till.
