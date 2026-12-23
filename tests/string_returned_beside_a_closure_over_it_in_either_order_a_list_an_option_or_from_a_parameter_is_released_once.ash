// expect: 29049432 0 162 324 18533370 1000
// A string returned beside a closure over it: the closure first, the pair inside a list literal,
// the pair inside Some, and the string a parameter instead of a let. The closure's environment and
// the aggregate each hold the string, so each needs a reference of its own; a string of 40 KB
// released twice ends the program at once. Then pairs of short strings and their closures kept in
// a list over 0, 1, 2 and 100,000 rounds and read after further allocations.
let recursive long n acc =
    if n <= 0
    then acc
    else long(n - 1)(acc + acc)

let held n = long(12)("0123456789" + Ashes.Text.fromInt(n))

let small n = "k" + Ashes.Text.fromInt(n) + "-kept-string-long-enough"

let closureFirst n =
    (let s = held(n)
    in
        (given (x) -> s + Ashes.Text.fromInt(x), s))

let inList n =
    (let s = held(n)
    in
        [(s, given (x) -> s + Ashes.Text.fromInt(x))])

let inSome n =
    (let s = held(n)
    in
        Some((s, given (x) -> s + Ashes.Text.fromInt(x))))

let ofParameter (s: Str) =
    (s, given (x) -> s + Ashes.Text.fromInt(x))

let keptLet n =
    (let s = small(n)
    in
        (s, given (x) -> s + Ashes.Text.fromInt(x)))

let measure (p: (Str, Int -> Str)) =
    match p with
        | (s, f) ->
            Ashes.Text.byteLength(s) + Ashes.Text.byteLength(f(1)) + Ashes.Text.byteLength(f(22))

let measureFirst n =
    match closureFirst(n) with
        | (f, s) ->
            Ashes.Text.byteLength(s) + Ashes.Text.byteLength(f(1)) + Ashes.Text.byteLength(f(22))

let measureList n =
    match inList(n) with
        | p :: _ -> measure(p)
        | [] -> 0

let measureSome n =
    match inSome(n) with
        | Some(p) -> measure(p)
        | None -> 0

let recursive go i total =
    if i <= 0
    then total
    else
        go(i - 1)(total + measureFirst(i) + measureList(i) + measureSome(i) + measure(i
        |> held
        |> ofParameter))

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) + "-filler-filler-filler" :: acc)

let recursive collect (n: Int) (acc: List((Str, Int -> Str))) =
    if n == 0
    then acc
    else
        collect(n - 1)(keptLet(n) :: ofParameter(small(n)) :: acc)

let recursive total (ps: List((Str, Int -> Str))) (sum: Int) =
    match ps with
        | [] -> sum
        | p :: rest -> total(rest)(sum + measure(p))

let kept (n: Int) =
    (let ps = collect(n)([])
    in
        let count = churn(1000)([])
        in total(ps)(count - 1000))

Ashes.IO.print(Ashes.Text.fromInt(go(50)(0)) + " " + Ashes.Text.fromInt(kept(0)) + " " + Ashes.Text.fromInt(kept(1)) + " " + Ashes.Text.fromInt(kept(2)) + " " + Ashes.Text.fromInt(kept(100000)) + " " + Ashes.Text.fromInt(churn(1000)([])))
