// expect: true false
let around initial =
    given (x) -> x == initial

let keep f = f

let delayed = keep(around)

let forward =
    given (u) -> around(u)

let first : Int -> Bool = delayed(1)

let second : Int -> Bool = forward(2)

Ashes.IO.print(Ashes.Trait.Show.show(first(1)) + " " + Ashes.Trait.Show.show(second(3)))
