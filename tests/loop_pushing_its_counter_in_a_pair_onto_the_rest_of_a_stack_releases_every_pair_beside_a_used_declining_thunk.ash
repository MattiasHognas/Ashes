// expect: used! 6-0n | t7-5t:5 t72-1,1j | 0-7,7j 0-1,1j 0-1,1j 0-1,1j | 7-7,7j 0-1,1j 0-1,1j 0-1,1j | 6-6n 0-1,1j 0-1,1j 0-1,1j / 5-5t:5 4-4,4j 3-3n 2-2t:2 1-1,1j 0-0n 7-7,7j | 0-7,7j 0-1,1j 0-1,1j 0-1,1j 2000
// A loop pushes a pair of its counter and a value onto the rest of the stack it walks. The
// counter is a loop parameter, and a cell reading one was taken for a value that may go with the
// parameter, so the stack stayed in the arena and kept every value. A counter is a number; a big
// integer that counts and a text handed on unchanged are values, and are kept while pushed.
// Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

type Val =
    | Name(Str)
    | Jobs(List(Str))
    | Two(Str, List(Str))

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let make v =
    if v % 3 == 0
    then Name(Ashes.Text.fromInt(v) + "n")
    else
        if v % 3 == 1
        then Jobs([Ashes.Text.fromInt(v), Ashes.Text.fromInt(v) + "j"])
        else Two(Ashes.Text.fromInt(v) + "t")([Ashes.Text.fromInt(v)])

let show a =
    match a with
        | Name(s) -> s
        | Jobs(js) -> Ashes.Text.join(",")(js)
        | Two(s, js) -> s + ":" + Ashes.Text.join(",")(js)

let recursive pairs i n acc =
    if i == n
    then acc
    else
        let x = make(i)
        in
            match acc with
                | (_, h) :: rest ->
                    if i % 2 == 0
                    then pairs(i + 1)(n)((0, h) :: rest)
                    else pairs(i + 1)(n)((i, x) :: (0, make(1)) :: rest)
                | [] -> pairs(i + 1)(n)((i, x) :: acc)

let recursive replaced i n acc =
    if i == n
    then acc
    else
        let x = make(i)
        in
            match acc with
                | _ :: rest -> replaced(i + 1)(n)((i, x) :: rest)
                | [] -> replaced(i + 1)(n)((i, x) :: (i + 1, make(i)) :: acc)

let recursive held i n acc seen =
    if i == n
    then (acc, seen)
    else
        let x = make(i)
        in
            match acc with
                | first :: rest -> held(i + 1)(n)((i, x) :: rest)(first :: seen)
                | [] -> held(i + 1)(n)((i, x) :: acc)((0, x) :: seen)

let recursive big i n limit acc =
    if n == limit
    then acc
    else
        match acc with
            | (_, h) :: rest -> big(i + 1)(n + 1N)(limit)((n, h) :: rest)
            | [] -> big(i + 1)(n + 1N)(limit)((n, make(i)) :: acc)

let recursive tagged i n tag acc =
    if i == n
    then acc
    else
        match acc with
            | _ :: rest -> tagged(i + 1)(n)(tag)((tag, make(i)) :: rest)
            | [] -> tagged(i + 1)(n)(tag)((tag, make(i)) :: (tag + "2", make(1)) :: acc)

let recursive showBig xs =
    match xs with
        | [] -> ""
        | (k, x) :: rest -> Ashes.Text.fromBigInt(k) + "-" + show(x) + " " + showBig(rest)

let recursive showTagged xs =
    match xs with
        | [] -> ""
        | (t, x) :: rest -> t + "-" + show(x) + " " + showTagged(rest)

let recursive showPairs xs =
    match xs with
        | [] -> ""
        | (n, x) :: rest -> Ashes.Text.fromInt(n) + "-" + show(x) + " " + showPairs(rest)

let one = pairs(1)(9)([])

let two = replaced(0)(8)(one)

let four = held(0)(7)(two)([])

let five = big(0)(0N)(7N)([])

let six = tagged(0)(6)("t" + Ashes.Text.fromInt(7))([])

let noise = churn(2000)([])

let output =
    showBig(five) + "| " + showTagged(six) + "| " + showPairs(one) + "| " + showPairs(two) + "| " + (match four with
        | (a, b) -> showPairs(a) + "/ " + showPairs(b)) + "| " + showPairs(one) + Ashes.Text.fromInt(Ashes.Collection.List.length(noise))

Ashes.IO.print(usedThunk(Unit) + " " + output)
