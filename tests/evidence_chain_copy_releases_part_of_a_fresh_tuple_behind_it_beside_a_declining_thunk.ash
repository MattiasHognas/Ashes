// expect: seed-7|seed-7|no|3840
// A function applies a constrained function to a part of its tuple argument and returns the
// closure the evidence chain made, copied onto the reference-counted heap; the copy holds its own
// reference, so the part is released behind it, and the kept string is read after 1,000 further
// allocations.
// An unused generic thunk declines closures from counted data.
let firstOf pair =
    match pair with
        | (head, _) -> head

let around label initial =
    given (x) ->
        if x == initial
        then label
        else "no"

let worker pair =
    around(firstOf(pair))(7)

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

let check = worker(("seed-" + Ashes.Text.fromInt(7), Ashes.Text.fromInt(7000)))

let noise =
    []
    |> churn(0)
    |> total(0)

let kept = check(7)

let again = check(7)

let other = check(8)

Ashes.IO.print(kept + "|" + again + "|" + other + "|" + Ashes.Text.fromInt(noise))
