// expect: c7,e7 21006
// `pick f xs = f(xs)` returns the result of the closure it captured as it is. That closure hands
// its counted list over owned; the forwarder's closure takes the closure's result-ownership bits, so
// the caller adopts the list instead of copying it and leaking the original (40,016 cells were live
// at exit). Called 0, 1, 2 and 10,000 times; the kept list is read after 1,000 further allocations.
import Ashes.Collection.List.append as appendList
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

Ashes.IO.print(Ashes.Text.join(",")(keep) + " " + Ashes.Text.fromInt(total + burned))
