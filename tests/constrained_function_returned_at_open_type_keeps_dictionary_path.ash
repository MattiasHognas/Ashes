// expect: true false true
// A constrained function whose value stays generic is applied through its dictionary at each use
let makeEq u =
    given (x) ->
        given (y) -> x == y

let eq = makeEq(Unit)

Ashes.IO.print(Ashes.Trait.Show.show(eq(1)(1)) + " " + Ashes.Trait.Show.show(eq(true)(false)) + " " + Ashes.Trait.Show.show(eq("a")("a")))
