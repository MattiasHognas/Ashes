// expect: true false true true
trait Seed(a) =
    | first : Unit -> a

implement Seed(Int) =
    | first =
        given (_unit) -> 1

implement Seed(Bool) =
    | first =
        given (_unit) -> true

let around initial =
    given (x) -> x == initial

let worker u =
    Unit
    |> Seed.first
    |> around

let relay u =
    given (x) -> worker(u)(x)

let check = relay(Unit)

let around2 initial label =
    given (x) -> x == initial && Ashes.Trait.Show.show(label) == "1"

let pick =
    given (u) -> around2(u)(u)

Ashes.IO.print(Ashes.Trait.Show.show(pick(1)(1)) + " " + Ashes.Trait.Show.show(pick(2)(3)) + " " + Ashes.Trait.Show.show(check(1)) + " " + Ashes.Trait.Show.show(check(true)))
