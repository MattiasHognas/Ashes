// expect: used! k9x9 zk4x4 | wk9x9 wzk4x4 | k6!k9 k3!z | k9x9 zk4x4 | 0,0,0,2931 | k9x9 1000
// A loop conses onto its own result in one arm, and its last arm only calls itself, with a cell
// consed onto a list a call made. The parameter's placement asks for the loop's result type, which
// the arms had not met to give when the last arm was lowered, so the parameter stayed in the arena
// and kept every list it was handed. The head is the parameter, a cell over it, or a string read
// from it; `swapped` has the arms the other way round. Runs of zero, one, two and a thousand steps;
// results and a list the caller still holds are read after a thousand further allocations.
// The declining helper is used: called once, its result printed before the rest.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else churn(n - 1)("junk" + Ashes.Text.fromInt(n) :: acc)

let text (n: Int) = Ashes.Text.fromInt(n)

let make (n: Int) = ["k" + text(n), "x" + text(n)]

let recursive whole (n: Int) (known: List(Str)) =
    if n == 0
    then []
    else
        let made = make(n)
        in
            if n % 3 == 0
            then known :: whole(n - 1)(made)
            else whole(n - 1)("z" :: made)

let recursive grown (n: Int) (known: List(Str)) =
    if n == 0
    then []
    else
        let made = make(n)
        in
            if n % 3 == 0
            then ("w" :: known) :: grown(n - 1)(made)
            else grown(n - 1)("z" :: made)

let recursive heads (n: Int) (known: List(Str)) =
    if n == 0
    then []
    else
        let made = make(n)
        in
            if n % 3 == 0
            then
                match known with
                    | first :: _ -> "k" + text(n) + "!" + first :: heads(n - 1)(made)
                    | [] -> heads(n - 1)(made)
            else heads(n - 1)("z" :: made)

let recursive swapped (n: Int) (known: List(Str)) =
    if n == 0
    then []
    else
        let made = make(n)
        in
            if n % 3 > 0
            then swapped(n - 1)("z" :: made)
            else known :: swapped(n - 1)(made)

let recursive total (xs: List(List(Str))) (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest ->
            total(rest)(acc + Ashes.Text.byteLength(Ashes.Text.join("")(x)))

let show (xs: List(List(Str))) =
    Ashes.Collection.List.foldLeft(given (s) ->
        given (x) -> s + Ashes.Text.join("")(x) + " ")("")(xs)

let four f =
    text(f(0)) + "," + text(f(1)) + "," + text(f(2)) + "," + text(f(1000))

let shared = make(9)

let first = whole(6)(shared)

let second = grown(6)(shared)

let third = heads(6)(shared)

let fourth = swapped(6)(shared)

let noise = churn(1000)([])

Ashes.IO.print(show(first) + "| " + show(second) + "| " + Ashes.Text.join(" ")(third) + " | " + show(fourth) + "| " + four(given (n) ->
    total(whole(n)(shared))(0)) + " | " + Ashes.Text.join("")(shared) + " " + text(Ashes.Collection.List.length(noise)))
