// expect: 42 1a5c 2a5c 3xy 1000
// A string `+` inside a lambda handed to foldLeft runs through Add(Str)'s dictionary: every concatenation it builds, called directly and through a closure over the parts, is released; the results are read after 1,000 further allocations, beside a used declining helper thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (n: Int) -> n + 1)(41)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let joined (u: Int) (parts: List(Str)) =
    Ashes.Collection.List.foldLeft(given (s) ->
        given (n) -> s + n)(Ashes.Text.fromInt(u))(parts)

let mk (parts: List(Str)) =
    given (u: Int) -> joined(u)(parts)

let f = mk(["a", Ashes.Text.fromInt(5), "c"])

let first = f(1)

let noise = churn(1000)([])

Ashes.IO.print(Ashes.Text.fromInt(usedThunk(0)) + " " + first + " " + f(2) + " " + joined(3)(["x", "y"]) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)))
