// expect: 4 3 3 3 | 5 7 | 6 | 5 11 | 5 51 | 7 | 733333 1000 | 102
// `over` returns a closure: at the last level one over its own string, which stays in the arena and
// is copied at the return, and above it a new one over a string the level below made, built on the
// counted heap. The self-call asks for the closure it applies, and the function answered for the
// copy alone, so the closure of every level above the last was left with its string. Depths of
// zero, one, three and a thousand, a let in between, a closure kept in a let and in a list beside
// the result, one the function passes on, one called by a function that cannot name its maker, the
// closures kept and called after further allocations, and 100000 rounds.
let make (n: Int) = Ashes.Text.fromInt(n) + "q"

let direct (i: Int) (depth: Int) =
    (let base = make(i)
    in
        let recursive over (n: Int) =
            if n == 0
            then
                given (x) -> x + x + base
            else
                let now = over(n - 1)("")
                in
                    given (x) -> x + now
        in over(depth)("k"))

let named (i: Int) (depth: Int) =
    (let base = make(i)
    in
        let recursive over (n: Int) =
            if n == 0
            then
                given (x) -> x + x + base
            else
                let g = over(n - 1)
                in
                    let now = g("a")
                    in
                        given (x) -> x + now
        in over(depth)("k"))

let kept (i: Int) (depth: Int) =
    (let base = make(i)
    in
        let recursive over (n: Int) =
            if n == 0
            then
                given (x) -> x + base
            else
                let now = over(n - 1)("b")
                in
                    let f =
                        given (x) -> x + now
                    in
                        let size =
                            Ashes.Text.byteLength(f("c")) + Ashes.Collection.List.length([f, f])
                        in
                            if size > 1000
                            then
                                given (x) -> x
                            else f
        in over(depth)("k"))

let chosen (i: Int) =
    (let base = make(i)
    in
        let recursive over (n: Int) =
            if n == 0
            then
                given (x: Str) -> x + base
            else
                let below = over(n - 1)
                in
                    if n == 2
                    then below
                    else
                        let now = below("d")
                        in
                            given (x: Str) -> x + now
        in over)

let apply f x = f(x)

let recursive churn (n: Int) (acc: List(Int)) =
    if n <= 0
    then acc
    else churn(n - 1)(n :: acc)

let recursive collect (n: Int) acc =
    if n == 0
    then acc
    else collect(n - 1)(chosen(n)(n % 4) :: acc)

let recursive total fs (acc: Int) =
    match fs with
        | [] -> acc
        | f :: rest ->
            total(rest)(acc + Ashes.Text.byteLength(f("e")))

let recursive rounds (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        rounds(i - 1)(acc + Ashes.Text.byteLength(direct(5)(i % 3)) + Ashes.Text.byteLength(apply(chosen(1))(1)("z")))

let list = collect(12)([])

let f = chosen(4)(3)

let first =
    "x"
    |> f
    |> Ashes.Text.byteLength

let later =
    []
    |> churn(1000)
    |> Ashes.Collection.List.length

let size s =
    s
    |> Ashes.Text.byteLength
    |> Ashes.Text.fromInt

Ashes.IO.print(size(direct(5)(0)) + " " + size(direct(5)(1)) + " " + size(direct(5)(3)) + " " + size(direct(5)(1000)) + " | " + size(named(5)(1)) + " " + size(named(5)(3)) + " | " + size(kept(5)(3)) + " | " + Ashes.Text.fromInt(first) + " " + Ashes.Text.fromInt(first + Ashes.Text.byteLength(f("xy"))) + " | " + size(apply(chosen(1))(3)("w")) + " " + Ashes.Text.fromInt(total(list)(0)) + " | " + size(apply(chosen(1))(2)("wwww")) + " | " + Ashes.Text.fromInt(rounds(100000)(0)) + " " + Ashes.Text.fromInt(later) + " | " + Ashes.Text.fromInt(total(list)(0) + total(list)(0)))
