// expect: ab7qr3
// The same closure beside an unused declining generic thunk: its stage type stays declined, so the call takes an arena copy of the part, the let owner is released, and the closure reads the copy
let adder (x: Str) =
    given (y) -> x + y

let other x =
    given (y) -> x + y

let labelAdder (n: Int) =
    (let parts = ["a" + "b", Ashes.Text.fromInt(n)]
    in
        match parts with
            | first :: _ -> adder(first)
            | [] -> adder(""))

let keptAdder = labelAdder(3)

let thunk f x =
    given (_u) -> f(x)

let recursive noise (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else noise(n - 1)(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz" :: acc)

let spent = noise(1000)([])

let viaGeneric z = other(z)

Ashes.IO.print(keptAdder("7") + viaGeneric("q")("r") + Ashes.Text.fromInt(viaGeneric(1)(2)))
