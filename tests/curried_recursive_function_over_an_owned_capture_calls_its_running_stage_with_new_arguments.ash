// expect: 6 200002 | 0 5 | 5 9 | 10 | 45 100 | 40 | 8 1008 | 15 7.5 | 100000
// Curried recursive functions that read an owned string of their scope and call themselves
// outside tail position. Each call goes to the running stage over an environment with the new
// arguments in it; it built the function's stages again on the counted heap, and at every level
// nothing released them. Arguments swapped, shadowed and used after the call, a body with tail calls
// and others, a tree of calls, a list and a string as the last argument, a result of an open type,
// and a closure over the changed arguments.
let make (n: Int) = Ashes.Text.fromInt(n) + "ab"

let base = make(7)

let size = Ashes.Text.byteLength(base)

let recursive total (n: Int) (x: Int) =
    if n == Ashes.Text.byteLength(base) - 3
    then x
    else total(n - 1)(x) + x

let recursive gap (a: Int) (b: Int) =
    if a <= 0
    then Ashes.Text.byteLength(base) - 3 + b
    else gap(b)(a - 1) + (a - a)

let recursive shadowed (n: Int) (x: Int) =
    if n <= Ashes.Text.byteLength(base) - 3
    then x
    else
        let inner =
            let n = 0
            in shadowed(n)(x + 1)
        in shadowed(n - 1)(inner) + (n - n)

let recursive mixed (n: Int) (k: Int) (acc: Int) =
    if n <= Ashes.Text.byteLength(base) - 3
    then acc
    else
        if n % 2 == 0
        then mixed(n - 1)(k)(acc + k)
        else mixed(n - 1)(k + 1)(acc) + 1

let recursive tree (depth: Int) (x: Int) =
    if depth <= Ashes.Text.byteLength(base) - 3
    then x
    else tree(depth - 1)(x + 1) + tree(depth - 1)(x + 2)

let recursive walk (n: Int) xs =
    match xs with
        | [] -> n + Ashes.Text.byteLength(base) - 3
        | x :: rest -> walk(n + 1)(rest) + (x - x)

let recursive grow (n: Int) (s: Str) =
    if n <= Ashes.Text.byteLength(base) - 3
    then s
    else grow(n - 1)(s + "x") + "y"

let recursive open n x =
    if n == Ashes.Text.byteLength(base) - 3
    then x
    else open(n - 1)(x) + x

let recursive adder (n: Int) (k: Int) =
    if n == Ashes.Text.byteLength(base) - 3
    then
        given (y: Int) -> y + k
    else
        let below = adder(n - 1)(k + 1)
        in
            given (y: Int) -> below(y) + n

let recursive upTo (n: Int) acc =
    if n <= 0
    then acc
    else upTo(n - 1)(n :: acc)

let recursive rounds (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else rounds(i - 1)(acc + total(2)(1) - 2)

let later =
    []
    |> upTo(1000)
    |> Ashes.Collection.List.length

let show n = Ashes.Text.fromInt(n)

Ashes.IO.print(show(total(2)(2)) + " " + show(total(100000)(2)) + " | " + show(gap(3)(3)) + " " + show(gap(0)(5)) + " | " + show(shadowed(3)(2)) + " " + show(shadowed(0)(9)) + " | " + show(mixed(5)(1)(2)) + " | " + show(tree(3)(0) + 9) + " " + show([]
|> upTo(100)
|> walk(0)) + " | " + show(""
|> grow(20)
|> Ashes.Text.byteLength) + " | " + show(adder(3)(1)(-2) + later - 1000 + 0) + " " + show(adder(3)(1)(-2) + later) + " | " + show(open(2)(5)) + " " + Ashes.Text.fromFloat(open(2)(2.5)) + " | " + show(rounds(100000)(0)))
