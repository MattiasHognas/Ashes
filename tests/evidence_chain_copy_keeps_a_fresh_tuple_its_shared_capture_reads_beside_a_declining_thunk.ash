// expect: lit|lit|no|3840
// A constrained function compares against a part of a fresh tuple through its Equatable evidence;
// the closure the evidence chain made is copied onto the reference-counted heap with that
// type-variable capture copied word for word, so the tuple is kept behind the copy and the
// comparison reads it after 1,000 further allocations.
let thunk f x =
    given (_u) -> f(x)

let firstOf pair =
    match pair with
        | (head, _) -> head

let around label initial =
    given (x) ->
        if x == initial
        then label
        else "no"

let worker u =
    ("seed-" + Ashes.Text.fromInt(u), "x")
    |> firstOf
    |> around("lit")

let recursive churn i acc =
    if i >= 1000
    then acc
    else churn(i + 1)(Ashes.Text.fromInt(i * 7) :: acc)

let recursive total acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> total(acc + Ashes.Text.byteLength(x))(rest)

let check = worker(7)

let noise =
    []
    |> churn(0)
    |> total(0)

let kept = check("seed-7")

let again = check("seed-" + Ashes.Text.fromInt(7))

let other = check("seed-8")

Ashes.IO.print(kept + "|" + again + "|" + other + "|" + Ashes.Text.fromInt(noise))
