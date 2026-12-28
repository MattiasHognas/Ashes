// expect: 14 5000050000 5 | xyzz 1001 | 5 9 | 55000 | 1000
// `sum` adds values of an open type, so it takes a dictionary first, and it reads `suffix`, an
// owned string of its scope. Every element calls the function again with the dictionary it was
// given: the closure that call asks for is the one already running. It was built again at every
// element, counted, with an environment and a counted copy of the function's own name, and a result
// of an open type may hold it, so nothing released it. `sumEqual` takes two dictionaries and
// `chain` returns a closure over the one of the level below. Sums of numbers and strings, lists of
// one, two and 100000 elements, the results read after further allocations.
let make (n: Int) = Ashes.Text.fromInt(n) + "ab"

let suffix = make(7)

let recursive sum xs =
    match xs with
        | [] -> Ashes.IO.panic(suffix)
        | x :: [] ->
            if Ashes.Text.byteLength(suffix) == 3
            then x
            else x + x
        | x :: rest -> x + sum(rest)

let recursive sumEqual xs =
    match xs with
        | [] -> Ashes.IO.panic(suffix)
        | x :: [] -> x
        | x :: rest ->
            if x == x
            then x + sumEqual(rest)
            else sumEqual(rest)

let recursive chain (n: Int) =
    if n == Ashes.Text.byteLength(suffix) - 3
    then
        given (x: Int) -> x + 1
    else
        let below = chain(n - 1)
        in
            given (x: Int) -> below(x) + 1

let recursive upTo (n: Int) acc =
    if n <= 0
    then acc
    else upTo(n - 1)(n :: acc)

let recursive letters (n: Int) acc =
    if n <= 0
    then acc
    else letters(n - 1)("a" :: acc)

let recursive rounds (n: Int) (total: Int) =
    if n <= 0
    then total
    else
        rounds(n - 1)(total + sum(upTo(10)([])))

let word = sum(["x", "y", "zz"])

let long = sum("b" :: letters(1000)([]))

let later =
    []
    |> upTo(1000)
    |> Ashes.Collection.List.length

let show n = Ashes.Text.fromInt(n)

Ashes.IO.print(show(sum([2, 4, 8])) + " " + show([]
|> upTo(100000)
|> sum) + " " + show(sum([5])) + " | " + word + " " + show(Ashes.Text.byteLength(long)) + " | " + show(sumEqual([2, 3])) + " " + show(chain(3)(5)) + " | " + show(rounds(1000)(0)) + " | " + show(later))
