// expect: seed-7|seed-7|no|3840
// A constrained function binds a part of a freshly built tuple and returns a reference-counted
// closure keeping it; the caller applying its evidence asks for the closure whole and takes it as
// its own, and the kept string is read after 1,000 further allocations.
// An unused generic thunk declines closures from counted data.
let firstOf pair =
    match pair with
        | (head, _) -> head

let around initial =
    (let head = firstOf(("seed-" + Ashes.Text.fromInt(7), Ashes.Text.fromInt(1000)))
    in
        given (x) ->
            if x == initial
            then head
            else "no")

let thunk f x =
    given (_u) -> f(x)

let recursive churn i acc =
    if i >= 1000
    then acc
    else churn(i + 1)(Ashes.Text.fromInt(i * 7) :: acc)

let recursive total acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> total(acc + Ashes.Text.byteLength(x))(rest)

let check = around(7)

let noise =
    []
    |> churn(0)
    |> total(0)

let kept = check(7)

let again = check(7)

let other = check(8)

Ashes.IO.print(kept + "|" + again + "|" + other + "|" + Ashes.Text.fromInt(noise))
