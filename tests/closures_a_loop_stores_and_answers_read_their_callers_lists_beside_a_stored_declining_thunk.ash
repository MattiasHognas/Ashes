// expect: used! 2618120 5000 22121 2618120
// Loops take two closures over lists, store them in the pair they match each round, and answer two
// of them. A stored thunk keeps closures of this type out of counted data, and the closures read a
// function that captures another one, so a loop's own copy of a closure reads the list the caller's
// closure read. The caller keeps the pairs, applies them after further allocations and again.
let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used")]

let recursive goSize acc rest =
    match rest with
        | [] -> acc
        | _ :: tail -> goSize(acc + 1)(tail)

let size xs = goSize(0)(xs)

let recursive build (i: Int) (t: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(t)("b" + Ashes.Text.fromInt(i * 1000 + t) :: acc)

let mk (n: Int) (t: Int) =
    (let xs = build(n)(t)([])
    in
        given (x: Int) ->
            x + size(xs) * 1000 + Ashes.Text.byteLength(Ashes.Text.join("")(xs)))

let recursive called (n: Int) (a: Int -> Int) (b: Int -> Int) =
    match (mk(n % 4 + 1)(n), b) with
        | (f, g) ->
            if n <= 0
            then (g, f)
            else called(n - 1)(b)(a)

let recursive swapped (n: Int) (a: Int -> Int) (b: Int -> Int) =
    match (mk(n % 4 + 1)(n), b) with
        | (f, g) ->
            if n <= 0
            then (g, g)
            else swapped(n - 1)(b)(f)

let recursive kept (n: Int) (acc: List((Int -> Int, Int -> Int))) =
    if n <= 0
    then acc
    else
        kept(n - 1)(called(n % 5)(mk(2)(n))(mk(3)(n)) :: swapped(n % 7)(mk(1)(n))(mk(4)(n)) :: acc)

let recursive sum (ps: List((Int -> Int, Int -> Int))) (acc: Int) =
    match ps with
        | [] -> acc
        | (f, g) :: rest -> sum(rest)(acc + f(1) * 10 + g(1))

let used =
    match storedThunks with
        | t :: _ -> t(0)
        | [] -> ""

let ps = kept(50)([])

let junk = build(5000)(7)([])

let one =
    1
    |> mk(4)
    |> swapped(200)(mk(1)(1))

Ashes.IO.print(used + " " + Ashes.Text.fromInt(sum(ps)(0)) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)) + " " + Ashes.Text.fromInt(sum([one])(0)) + " " + Ashes.Text.fromInt(sum(ps)(0)))
