// expect: ran t3t1,t2
// The value of the program's last line is released at exit: a record over a new list on a top-level one.
type Rec =
    | name: Str
    | items: List(Str)

let tx i = "t" + Ashes.Text.fromInt(i)

let top = [tx(1), tx(2)]

let held = tx(3)

let show = Ashes.IO.print("ran " + held + Ashes.Text.join(",")(top))

Rec(name = held, items = tx(9) :: top)
