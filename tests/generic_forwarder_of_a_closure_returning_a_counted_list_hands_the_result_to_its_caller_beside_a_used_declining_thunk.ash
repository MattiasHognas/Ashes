// expect: 5 c7,e7 21006
// The generic forwarder of a closure returning a counted list, beside a used declining thunk.
import Ashes.Collection.List.append as appendList
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let pick f (entries: List(Str)) = f(entries)

let build (n: Int) =
    pick(given (extra) -> appendList(["c" + Ashes.Text.fromInt(n)])(extra))(["e" + Ashes.Text.fromInt(n)])

let recursive churn n acc =
    if n == 0
    then acc
    else
        churn(n - 1)(acc + Ashes.Collection.List.length(build(n)))

let keep = build(7)

let recursive burn n acc =
    if n == 0
    then acc
    else burn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let burned =
    []
    |> burn(1000)
    |> Ashes.Collection.List.length

let total = churn(0)(0) + churn(1)(0) + churn(2)(0) + churn(10000)(0)

Ashes.IO.print(Ashes.Text.fromInt(0
|> usedThunk
|> Ashes.Text.length) + " " + Ashes.Text.join(",")(keep) + " " + Ashes.Text.fromInt(total + burned))
