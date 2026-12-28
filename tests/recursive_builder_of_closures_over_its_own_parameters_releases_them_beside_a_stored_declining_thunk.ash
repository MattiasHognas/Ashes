// expect: s1s23,s2s1x2,s1xs2x1,s12,s1y1,s1ygs1yy,31 4100used!
// A recursive function lists closures over its own string parameters, which it swaps and extends on
// the way down, or over a closure it was handed: every call releases the strings it was given, and
// each closure still reads what it captured after other strings were built in between.
let thunk f x =
    given (_u) -> f(x)

// The thunk's closures are kept in a list that is read later: its label is held by data, so it
// declines every function type it may be.
let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

let mkS (i: Int) = "s" + Ashes.Text.fromInt(i)

let recursive swap (s: Str) (t: Str) (n: Int) =
    if n <= 0
    then []
    else
        (given (u: Unit) -> s + t + Ashes.Text.fromInt(n)) :: swap(t)(s + "x")(n - 1)

let recursive mixed (g: Unit -> Str) (s: Str) (n: Int) =
    if n <= 0
    then
        (given (u: Unit) -> g(u) + s) :: []
    else
        (given (u: Unit) -> s + Ashes.Text.fromInt(n)) :: mixed(given (u: Unit) -> s + "g")(s + "y")(n - 1)

let recursive show (fs: List(Unit -> Str)) (acc: Str) =
    match fs with
        | [] -> acc
        | f :: rest -> show(rest)(acc + f(Unit) + ",")

let recursive noise (i: Int) (acc: Str) =
    if i <= 0
    then Ashes.Text.length(acc)
    else noise(i - 1)(acc + Ashes.Text.fromInt(i))

let once (i: Int) =
    (let a =
        swap(mkS(i))(mkS(i + 1))(3)
    in
        let c =
            mixed(given (u: Unit) -> mkS(i))(mkS(i))(2)
        in
            let k = noise(20)("")
            in show(a)("") + show(c)("") + Ashes.Text.fromInt(k))

let recursive lp (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        lp(i - 1)(acc + Ashes.Text.length(once(i % 5)))

Ashes.IO.print(once(1) + " " + Ashes.Text.fromInt(lp(100)(0)) + usedThunk(0))
