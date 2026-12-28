// expect: 2s1s2b,/-s1b,/2s1s2brs1s2b,2s1s2b,2s1s2b, 3s1s2s3b,/-s1s2b,/3s1s2s3b3s1s2s3b,-s1s2s3b,3s1s2s3b, 41000
type Col =
    | Red
    | Blue
    | Mix(Int)

let str (n: Int) = "s" + Ashes.Text.fromInt(n)

let recursive make (n: Int) =
    if n <= 0
    then []
    else str(n) :: make(n - 1)

let recursive names (xs: List(Str)) (acc: Str) =
    match xs with
        | [] -> acc
        | x :: rest -> names(rest)(x + acc)

let recursive showL (xss: List(List(Str))) (acc: Str) =
    match xss with
        | [] -> acc
        | xs :: rest -> showL(rest)(acc + names(xs)("") + ",")

let num a =
    match a with
        | Some(k) -> Ashes.Text.fromInt(k)
        | None -> "-"

let overLet (n: Int) =
    (let ts = make(n)
    in (Some(n), ("b" :: ts) :: []))

let overRest (n: Int) =
    match make(n) with
        | x :: rest -> (None, ("b" :: rest) :: [])
        | [] -> (Some(n), [])

let flat (n: Int) =
    (let ts = make(n)
    in
        let p = (Mix(n), "b" :: ts)
        in p)

let chosen (n: Int) =
    (let ts = make(n)
    in
        if n % 2 == 0
        then (Red, ("b" :: ts) :: [])
        else (Mix(n), ("b" :: ts) :: []))

let nested (n: Int) =
    (let ts = make(n)
    in
        match n % 3 with
            | 0 -> ((n, None), (("b" :: ts) :: []) :: [])
            | _ -> ((n, Some(n)), (("b" :: ts) :: []) :: []))

let beside (n: Int) =
    (let ts = make(n)
    in ([Some(n), None], ("b" :: ts) :: []))

let read (row: (Maybe(Int), List(List(Str)))) =
    match row with
        | (a, xss) -> num(a) + showL(xss)("") + "/"

let col a =
    match a with
        | Red -> "r"
        | Blue -> "l"
        | Mix(k) -> Ashes.Text.fromInt(k)

let line (n: Int) =
    read(overLet(n)) + read(overRest(n)) + (match flat(n) with
        | (a, xs) -> col(a) + names(xs)("")) + (match chosen(n) with
        | (a, xss) -> col(a) + showL(xss)("")) + (match nested(n) with
        | ((k, a), xss :: _) -> num(a) + showL(xss)("")
        | _ -> "?") + (match beside(n) with
        | (a :: _, xss) -> num(a) + showL(xss)("")
        | _ -> "?")

let recursive go (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        go(n - 1)(acc + Ashes.Text.length(line(n % 5)))

Ashes.IO.print(line(2) + " " + line(3) + " " + Ashes.Text.fromInt(go(1000)(0)))
