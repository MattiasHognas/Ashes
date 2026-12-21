// expect: seed-7,m|seed-7,m|no|1000
// The same program beside an unused declining helper.
// A constrained function returns a closure keeping its first argument, a list taken out of a fresh
// tuple: the stage is handed an arena copy of the list and the counted list is released at once; the
// closure is read after 1,000 further allocations.
import Ashes.Collection.List as List
let thunk f x =
    given (_u) -> f(x)

let firstOf pair =
    match pair with
        | (head, _) -> head

let around label initial =
    given (x) ->
        if x == initial
        then label
        else ["no"]

let worker u =
    around(firstOf((["seed-" + Ashes.Text.fromInt(u), "m"], "x")))(7)

let recursive churn i acc =
    if i >= 1000
    then acc
    else churn(i + 1)(Ashes.Text.fromInt(i * 7) :: acc)

let recursive joined acc xs =
    match xs with
        | [] -> acc
        | x :: rest ->
            if acc == ""
            then joined(x)(rest)
            else joined(acc + "," + x)(rest)

let check = worker(7)

let noise =
    []
    |> churn(0)
    |> List.length

Ashes.IO.print(joined("")(check(7)) + "|" + joined("")(check(7)) + "|" + joined("")(check(8)) + "|" + Ashes.Text.fromInt(noise))
