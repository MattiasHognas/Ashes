// expect: 14 2
// A record generalized over Add holding a constrained function, read by a field read at the settled type
type Holder(a) =
    | run: a -> a
    | count: Int

let double x = x + x

let holder = Holder(run = double, count = 1)

let recursive noise (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else noise(n - 1)(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz" :: acc)

let spent = noise(1000)([])

let viaField = holder.run(7)

Ashes.IO.print(Ashes.Text.fromInt(viaField) + " " + Ashes.Text.fromInt(holder.run(1)))
