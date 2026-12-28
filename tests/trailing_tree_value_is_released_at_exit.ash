// expect: ran t3t1,t2
// The value of the program's last line is released at exit: a tree over new texts and a held one.
type Tree =
    | Leaf(Str)
    | Node(Tree, Tree)

let tx i = "t" + Ashes.Text.fromInt(i)

let top = [tx(1), tx(2)]

let held = tx(3)

let show = Ashes.IO.print("ran " + held + Ashes.Text.join(",")(top))

Leaf(tx(8))
|> Node(Leaf(held))
|> Node(7
|> tx
|> Leaf)
