// expect: 0 6 0 6 0 6 0 6 ;10 7 9 7 9 7 9 7 ;0 8 7 0 8 7 0 8 ;6 7 6 7 6 7 6 7 ;12 12 0 12 10 12 0 12 ;13 16 19 22 8 11 14 17 ;4890,9893,6266,9341,11025,19229;4890,9893,6266,9341,11025,19229;1000
// A function binds a text with a let and returns a constructor holding it on some arms only: beside
// a constructor without fields, on both arms, on two of three arms of a match, under a second let,
// inside a second choice, and in a loop whose own parameter the constructor holds too. Calls with
// 0 to 7, 1,000 calls of each in a loop, and results read again after 1,000 further allocations.
type Held(a) =
    | Held(Str, a)
    | Empty

let num (n: Int) = Ashes.Text.fromInt(n)

let tagOf (n: Int) =
    if n == 0
    then "none"
    else num(n) + "a!"

let sizeOf h =
    match h with
        | Held(s, (v, k)) -> Ashes.Text.length(s) + Ashes.Text.length(v) + k
        | Empty -> 0

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)("filler" + num(n) :: acc)

let some v (n: Int) =
    (let tag = tagOf(n)
    in
        if n % 2 == 0
        then Empty
        else Held(tag)((v, 1)))

let either (n: Int) =
    (let tag = tagOf(n)
    in
        if n % 2 == 0
        then Held(tag)(("even", 2))
        else Held(tag)(("odd", 1)))

let three (n: Int) =
    (let tag = tagOf(n)
    in
        match n % 3 with
            | 0 -> Empty
            | 1 -> Held(tag)(("one", 2))
            | _ -> Held("x")((tag, 3)))

let under (n: Int) =
    (let tag = tagOf(n)
    in
        let more = tagOf(n + 1)
        in
            if n % 2 == 0
            then Held(more)(("m", 2))
            else Held(tag)((more, 1)))

let inside (n: Int) =
    (let tag = tagOf(n)
    in
        if n % 2 == 0
        then
            if n % 4 == 0
            then Held(tag)((tag, 4))
            else Empty
        else
            let more = tag + "!"
            in
                match n % 3 with
                    | 0 -> Held(more)(("three", 3))
                    | _ -> Held(tag)((more, 5)))

let recursive last (n: Int) (seen: Str) =
    (let tag = tagOf(n)
    in
        if n % 4 == 0
        then
            if n % 8 == 0
            then Held(tag)((seen, 8))
            else Held(seen)((tag, 4))
        else last(n - 1)(seen + tag))

let make (k: Int) (n: Int) =
    match k with
        | 0 -> some("v" + num(n))(n)
        | 1 -> either(n)
        | 2 -> three(n)
        | 3 -> under(n)
        | 4 -> inside(n)
        | _ -> last(n)("s")

let recursive line (k: Int) (n: Int) (acc: Str) =
    if n == 8
    then acc
    else
        line(k)(n + 1)(acc + num(n
        |> make(k)
        |> sizeOf) + " ")

let recursive keep (k: Int) (n: Int) (acc: List(Held((Str, Int)))) =
    if n == 0
    then acc
    else keep(k)(n - 1)(make(k)(n) :: acc)

let recursive total (hs: List(Held((Str, Int)))) (acc: Int) =
    match hs with
        | [] -> acc
        | h :: rest -> total(rest)(acc + sizeOf(h))

let k0 = keep(0)(1000)([])

let k1 = keep(1)(1000)([])

let k2 = keep(2)(1000)([])

let k3 = keep(3)(1000)([])

let k4 = keep(4)(1000)([])

let k5 = keep(5)(1000)([])

let totals (u: Int) =
    num(total(k0)(0)) + "," + num(total(k1)(0)) + "," + num(total(k2)(0)) + "," + num(total(k3)(0)) + "," + num(total(k4)(0)) + "," + num(total(k5)(0))

let before = totals(0)

let noise = churn(1000)([])

Ashes.IO.print(line(0)(0)("") + ";" + line(1)(0)("") + ";" + line(2)(0)("") + ";" + line(3)(0)("") + ";" + line(4)(0)("") + ";" + line(5)(0)("") + ";" + before + ";" + totals(1) + ";" + num(noise))
