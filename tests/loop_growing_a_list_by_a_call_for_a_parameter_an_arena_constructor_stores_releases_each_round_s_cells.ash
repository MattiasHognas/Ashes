// expect: 100,0,100,100,1000;0,0,0,2,1000;1,1,3,2,1000;5,488885,7,2,1000
// A type holds a closure of a kind that is never counted, so its constructors stay in the arena. A
// loop has a call put new cells in front of a list parameter that such a constructor stores in the
// next round: the constructor handed on alone, consed onto an accumulator, two cells a round, and a
// call that returns the list as it got it. Loops of 0, 1, 2 and 100,000 rounds, read after 1,000
// further allocations.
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

type H =
    | Cell(List(Str))
    | Fn(Int -> Int)

let num (n: Int) = Ashes.Text.fromInt(n)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(num(n) :: acc)

let headLength js =
    match js with
        | x :: _ -> Ashes.Text.length(x)
        | [] -> 0

let sizeH h =
    match h with
        | Cell(js) -> headLength(js)
        | Fn(f) -> f(100)

let recursive sumHs hs (acc: Int) =
    match hs with
        | [] -> acc
        | h :: rest -> sumHs(rest)(acc + sizeH(h))

let grow xs (i: Int) = num(i) :: xs

let growTwo xs (i: Int) = "kk" + num(i) :: num(i) :: xs

let same (xs: List(Str)) = xs

let recursive lastOnly i n prev last =
    if i == n
    then [last]
    else
        lastOnly(i + 1)(n)(grow(prev)(i))(Cell(prev))

let recursive kept i n prev acc =
    if i == n
    then acc
    else
        kept(i + 1)(n)(grow(prev)(i))(Cell(prev) :: acc)

let recursive twoCells i n prev last =
    if i == n
    then [last]
    else
        twoCells(i + 1)(n)(growTwo(prev)(i))(Cell(prev))

let recursive unchanged i n prev last =
    if i == n
    then [last]
    else
        unchanged(i + 1)(n)(same(prev))(Cell(prev))

let row (n: Int) =
    (let alone =
        lastOnly(0)(n)([])(Fn(given (x) -> x))
    in
        let all = kept(0)(n)([])([])
        in
            let two =
                twoCells(0)(n)([])(Fn(given (x) -> x))
            in
                let stays =
                    unchanged(0)(n)(["ab"])(Fn(given (x) -> x))
                in
                    let noise = churn(1000)([])
                    in
                        num(sumHs(alone)(0)) + "," + num(sumHs(all)(0)) + "," + num(sumHs(two)(0)) + "," + num(sumHs(stays)(0)) + "," + num(Ashes.Collection.List.length(noise)))

Ashes.IO.print(row(0) + ";" + row(1) + ";" + row(2) + ";" + row(100000))
