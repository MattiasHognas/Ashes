// expect: a37a68qr3
// A closure over the first part of a let-owned list of fresh strings beside an unused declining generic thunk and an unadmitted generic stage: the part is passed as an arena copy, the list released, and two such closures are read after further allocations
let adder (x: Str) =
    given (y) -> x + y

let other x =
    given (y) -> x + y

let labelAdder (n: Int) =
    (let parts = ["a" + Ashes.Text.fromInt(n), Ashes.Text.fromInt(n * 2) + "b"]
    in
        match parts with
            | first :: _ -> adder(first)
            | [] -> adder(""))

let keptAdder = labelAdder(3)

let otherAdder = labelAdder(6)

let thunk f x =
    given (_u) -> f(x)

let recursive noise (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else noise(n - 1)(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz" :: acc)

let spent = noise(1000)([])

let viaGeneric z = other(z)

Ashes.IO.print(keptAdder("7") + otherAdder("8") + viaGeneric("q")("r") + Ashes.Text.fromInt(viaGeneric(1)(2)))
