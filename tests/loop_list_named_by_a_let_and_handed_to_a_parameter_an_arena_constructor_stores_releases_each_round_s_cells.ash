// expect: used!100,100,100,0,100,1000;0,0,1,0,1,1000;1,1,1,1,1,1000;5,5,5,488885,5,1000
// A type holds a closure of a kind that is never counted, so its constructors stay in the arena. A
// loop names a new list by a let and hands it to a list parameter that such a constructor stores in
// the next round: the let over a call that puts a cell in front of the parameter, over a cons
// written in place, the named list stored by the constructor of the same round, every constructor
// kept in an accumulator, and two lets one over the other. Loops of 0, 1, 2 and 100,000 rounds,
// read after 1,000 further allocations.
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

let recursive overCall i n prev last =
    if i == n
    then [last]
    else
        let more = grow(prev)(i)
        in overCall(i + 1)(n)(more)(Cell(prev))

let recursive overCons i n prev last =
    if i == n
    then [last]
    else
        let more = num(i) :: prev
        in overCons(i + 1)(n)(more)(Cell(prev))

let recursive sameRound i n prev last =
    if i == n
    then [last]
    else
        let more = grow(prev)(i)
        in sameRound(i + 1)(n)(more)(Cell(more))

let recursive kept i n prev acc =
    if i == n
    then acc
    else
        let more = grow(prev)(i)
        in kept(i + 1)(n)(more)(Cell(prev) :: acc)

let recursive twoLets i n prev last =
    if i == n
    then [last]
    else
        let first = grow(prev)(i)
        in
            let more = grow(first)(i + 1)
            in twoLets(i + 1)(n)(more)(Cell(first))

let row (n: Int) =
    (let a =
        overCall(0)(n)([])(Fn(given (x) -> x))
    in
        let b =
            overCons(0)(n)([])(Fn(given (x) -> x))
        in
            let c =
                sameRound(0)(n)([])(Fn(given (x) -> x))
            in
                let d = kept(0)(n)([])([])
                in
                    let e =
                        twoLets(0)(n)([])(Fn(given (x) -> x))
                    in
                        let noise = churn(1000)([])
                        in
                            num(sumHs(a)(0)) + "," + num(sumHs(b)(0)) + "," + num(sumHs(c)(0)) + "," + num(sumHs(d)(0)) + "," + num(sumHs(e)(0)) + "," + num(Ashes.Collection.List.length(noise)))

Ashes.IO.print(usedThunk(0) + row(0) + ";" + row(1) + ";" + row(2) + ";" + row(100000))
