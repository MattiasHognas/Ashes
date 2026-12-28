// expect: 100,0,101,1000;0,0,1,1000;1,1,2,1000;3,199998,4,1000
// A type holds a closure of a kind that is never counted, so its constructors stay in the arena. A
// loop hands a list a call just built to a parameter that such a constructor stores in the next
// round: the constructor handed on alone, consed onto an accumulator, and beside a string parameter
// a call also built. Loops of 0, 1, 2 and 100,000 rounds, read after 1,000 further allocations.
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

let sizeH h =
    match h with
        | Cell(js) -> Ashes.Collection.List.length(js)
        | Fn(f) -> f(100)

let recursive sumHs hs (acc: Int) =
    match hs with
        | [] -> acc
        | h :: rest -> sumHs(rest)(acc + sizeH(h))

let recursive lastOnly i n prev last =
    if i == n
    then [last]
    else
        lastOnly(i + 1)(n)(churn(1 + i % 3)([]))(Cell(prev))

let recursive kept i n prev acc =
    if i == n
    then acc
    else
        kept(i + 1)(n)(churn(1 + i % 3)([]))(Cell(prev) :: acc)

let recursive beside i n prev label last =
    if i == n
    then [last, Cell([label])]
    else
        beside(i + 1)(n)(churn(1 + i % 3)([]))(num(i))(Cell(prev))

let row (n: Int) =
    (let alone =
        lastOnly(0)(n)([])(Fn(given (x) -> x))
    in
        let all = kept(0)(n)([])([])
        in
            let two =
                beside(0)(n)([])("s")(Fn(given (x) -> x))
            in
                let noise = churn(1000)([])
                in
                    num(sumHs(alone)(0)) + "," + num(sumHs(all)(0)) + "," + num(sumHs(two)(0)) + "," + num(Ashes.Collection.List.length(noise)))

Ashes.IO.print(row(0) + ";" + row(1) + ";" + row(2) + ";" + row(100000))
