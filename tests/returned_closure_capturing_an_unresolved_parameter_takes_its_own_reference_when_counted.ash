// A factory whose returned closure captures a parameter whose type inference never resolved: the
// capture holds any word, so the closure's environment copy tests its representation — a counted
// cell takes a reference of its own, and anything else (a scalar or an arena-local cell) shares
// the word as it stands. A string-shaped copy-out would read the word's value as a pointer.
// expect: false
let around initial =
    given (x) -> x == initial

let factory = around

let first : Int -> Bool = factory(2)

3
|> first
|> Ashes.Trait.Show.show
|> Ashes.IO.print
