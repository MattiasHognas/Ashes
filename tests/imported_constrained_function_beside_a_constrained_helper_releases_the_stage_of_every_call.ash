// expect: 0+ 1+ 2+ 1000+ rounds=5000
// A constrained function brought in by an import selector, called beside a constrained helper of
// the program: the selector's binding takes the evidence alone and forwards it, and the stage it
// returned was asked for and, having no arena copy, kept: a closure with its environment on every
// call. Sorting lists of 0, 1, 2 and 1,000 texts, and 1,000 sorts in a loop.
import Ashes.Collection.List.sort
let through left right = left <= right

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i * 7919 % 1000) :: acc)

let recursive ordered (xs: List(Str)) =
    match xs with
        | a :: b :: rest ->
            if through(a)(b)
            then ordered(b :: rest)
            else false
        | _ -> true

let check (n: Int) =
    (let xs =
        []
        |> build(n)
        |> sort
    in
        Ashes.Text.fromInt(Ashes.Collection.List.length(xs)) + (if ordered(xs)
        then "+"
        else "-"))

let recursive rounds (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        rounds(i - 1)(acc + Ashes.Collection.List.length([]
        |> build(i % 5)
        |> sort) + Ashes.Collection.List.length(sort([i, 3, 1])))

Ashes.IO.print(check(0) + " " + check(1) + " " + check(2) + " " + check(1000) + " rounds=" + Ashes.Text.fromInt(rounds(1000)(0)))
