// expect: 2 1
let a =
    Ashes.Collection.Map.empty
    |> Ashes.Collection.Map.setStr("y")(2)
    |> Ashes.Collection.Map.setStr("x")(1)

let b = Ashes.Collection.Map.setStr("x")("s")(Ashes.Collection.Map.empty)

Ashes.IO.print(Ashes.Text.fromInt(Ashes.Collection.Map.size(a)) + " " + Ashes.Text.fromInt(Ashes.Collection.Map.size(b)))
