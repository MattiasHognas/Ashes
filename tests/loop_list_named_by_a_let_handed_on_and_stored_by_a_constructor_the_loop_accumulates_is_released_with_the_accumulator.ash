// expect: used!0,1,0,0,0,1000;2,2,2,3,1,1000;5,5,6,7,2,1000;324854,145348,648710,325353,491884,1000
// A type holds a closure of a kind that is never counted, so its constructors stay in the arena. A
// loop names a new list by a let, hands it to a list parameter, and stores it in the same round
// in a constructor consed onto the accumulator it returns: in every round, in one round of three,
// and twice in a round. Loops of 0, 1, 2 and 100,000 rounds, every list read whole after 1,000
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

let recursive total xs (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest -> total(rest)(acc + Ashes.Text.length(x))

let whole h =
    match h with
        | Cell(js) -> total(js)(0)
        | Fn(f) -> f(100)

let recursive sumAll hs (acc: Int) =
    match hs with
        | [] -> acc
        | h :: rest -> sumAll(rest)(acc + whole(h))

let recursive kept i n prev acc =
    if i == n
    then acc
    else
        let more = grow(prev)(i)
        in kept(i + 1)(n)(more)(Cell(more) :: acc)

let recursive oneInThree i n prev acc =
    if i == n
    then Cell(prev) :: acc
    else
        if i % 3 == 0
        then oneInThree(i + 1)(n)(prev)(Cell(prev) :: acc)
        else
            let more = grow(prev)(i)
            in
                if i % 3 == 1
                then oneInThree(i + 1)(n)(more)(Cell(more) :: acc)
                else oneInThree(i + 1)(n)(more)(acc)

let recursive twice i n prev acc =
    if i == n
    then acc
    else
        let more = grow(prev)(i)
        in twice(i + 1)(n)(more)(Cell(more) :: Cell(more) :: acc)

let handedOn (n: Int) =
    kept(0)(n)(churn(2)([]))([])

let row (n: Int) =
    (let a =
        kept(0)(n % 500)(churn(1)([]))([])
    in
        let b =
            oneInThree(0)(n % 500)(churn(1)([]))([])
        in
            let c = twice(0)(n % 500)([])([])
            in
                let d = handedOn(n % 500)
                in
                    let e = kept(0)(n)([])([])
                    in
                        let noise = churn(1000)([])
                        in
                            num(sumAll(a)(0)) + "," + num(sumAll(b)(0)) + "," + num(sumAll(c)(0)) + "," + num(sumAll(d)(0)) + "," + num(sumHs(e)(0)) + "," + num(Ashes.Collection.List.length(noise)))

Ashes.IO.print(usedThunk(0) + row(0) + ";" + row(1) + ";" + row(2) + ";" + row(100499))
