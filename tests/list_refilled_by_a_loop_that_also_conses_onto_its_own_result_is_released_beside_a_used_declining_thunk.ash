// expect: used! 0,0,3,1500 0,0,3,1500 | k4+k5x5 k2+k3x3 k2+k3x3 k1+k2x2 | k1 y6 y5! y3 y2 y1 k1 x1 | k1,x1 1000
// A loop conses onto its own result in one arm and only loops in another, and hands a list on: a
// call's result in one arm, cells consed onto one in the other. Left in the arena the list
// kept each call's result; it is counted now, and released at the back edge. `walk` also takes the
// list apart, its heads going into the result and back into the list, and `keeps` reads the list of
// the step before. Runs of zero, one, two and a thousand steps; the lists the loops returned
// and one the caller still holds are read after a thousand further allocations.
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

let recursive total (xs: List(Str)) (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest -> total(rest)(acc + Ashes.Text.byteLength(x))

let make (n: Int) = ["k" + Ashes.Text.fromInt(n), "x" + Ashes.Text.fromInt(n)]

let recursive some (n: Int) (known: List(Str)) =
    if n == 0
    then []
    else
        let found = make(n % 10)
        in
            if n % 2 == 1
            then some(n - 1)("z" :: found)
            else Ashes.Text.fromInt(total(known)(0) % 2) + "ab" :: some(n - 1)(found)

let recursive options (n: Int) (known: List(Maybe(Str))) =
    if n == 0
    then []
    else
        let found =
            n % 10
            |> make
            |> Ashes.Collection.List.map(given (s) -> Some(s))
        in
            if n % 2 == 1
            then options(n - 1)(found)
            else
                match known with
                    | Some(s) :: _ -> s + "b" :: options(n - 1)(None :: found)
                    | _ -> "abc" :: options(n - 1)(None :: None :: found)

let recursive keeps (n: Int) (known: List(Str)) =
    if n == 0
    then []
    else
        let found = make(n)
        in
            if n == 3
            then "k2+" + Ashes.Text.join("")(found) :: keeps(n - 1)(found)
            else
                if n == 5
                then keeps(n - 1)(found)
                else "k" + Ashes.Text.fromInt(n) + "+" + Ashes.Text.join("")(known) :: keeps(n - 1)(found)

let recursive walk (n: Int) (work: List(Str)) =
    if n == 0
    then work
    else
        match work with
            | [] ->
                n
                |> make
                |> walk(n - 1)
            | x :: rest ->
                if n % 4 == 0
                then walk(n - 1)(x + "!" :: rest)
                else x :: walk(n - 1)("y" + Ashes.Text.fromInt(n) :: make(n))

let text (n: Int) = Ashes.Text.fromInt(n)

let four f =
    text(f(0)) + "," + text(f(1)) + "," + text(f(2)) + "," + text(f(1000))

let shared = make(1)

let kept = keeps(5)([])

let walked = walk(6)(shared)

let noise = churn(1000)([])

Ashes.IO.print(four(given (n) ->
    total(some(n)(shared))(0)) + " " + four(given (n) ->
    total(options(n)([]))(0)) + " | " + Ashes.Text.join(" ")(kept) + " | " + Ashes.Text.join(" ")(walked) + " | " + Ashes.Text.join(",")(shared) + " " + text(Ashes.Collection.List.length(noise)))
