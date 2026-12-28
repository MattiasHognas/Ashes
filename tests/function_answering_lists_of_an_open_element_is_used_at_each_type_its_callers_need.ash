// expect: k--.a-.103 ---.--.100 ----.g--.101 f--.h--. 122 vt2odd13et1t2t1 p--.108 l-.m--.9 34213
type Shape =
    | Tail
    | Other(Str)

type Held(a) =
    | shapes: List(Maybe(a))
    | count: Int

let tx i = "t" + Ashes.Text.fromInt(i)

let len xs =
    xs
    |> Ashes.Collection.List.length
    |> Ashes.Text.fromInt

let recursive initial (count: Int) =
    if count == 0
    then []
    else None :: initial(count - 1)

let recursive plain count =
    if count == 0
    then []
    else None :: plain(count - 1)

let recursive evens count =
    if count == 0
    then []
    else None :: odds(count - 1)
and odds count =
    if count == 0
    then [None]
    else evens(count - 1)

let recursive down i n =
    if i == n
    then ([], [[]])
    else down(i + 1)(n)

let recursive outcomes i =
    if i == 0
    then []
    else
        (if i % 2 == 0
        then
            i
            |> tx
            |> Error
        else Error("odd")) :: outcomes(i - 1)

let recursive rights i acc =
    if i == 0
    then acc
    else
        rights(i - 1)(Ok(tx(i)) :: acc)

let passed n = initial(n)

let twice x n = (x, passed(n), x)

let localOnes n =
    (let recursive go i =
        if i == 0
        then []
        else None :: go(i - 1)
    in go(n))

let localBoth n =
    (let recursive go i =
        if i == 0
        then []
        else None :: go(i - 1)
    in
        (match Some(n) :: go(n) with
            | Some(k) :: rest -> k + Ashes.Collection.List.length(rest)
            | _ -> 0) + (match Some("s") :: go(1) with
            | Some(s) :: _ -> Ashes.Text.byteLength(s)
            | _ -> 0))

let recursive show (xs: List(Maybe(Shape))) =
    match xs with
        | [] -> "."
        | Some(Other(s)) :: rest -> s + show(rest)
        | _ :: rest -> "-" + show(rest)

let recursive texts xs =
    match xs with
        | [] -> "."
        | Some(s) :: rest -> s + texts(rest)
        | None :: rest -> "-" + texts(rest)

let recursive total xs =
    match xs with
        | [] -> 0
        | Some(n) :: rest -> n + total(rest)
        | None :: rest -> 100 + total(rest)

let recursive said xs =
    match xs with
        | [] -> ""
        | Ok(s) :: rest -> s + said(rest)
        | Error(e) :: rest -> e + said(rest)

let recursive summed xs =
    match xs with
        | [] -> 0
        | Ok(n) :: rest -> n + summed(rest)
        | Error(e) :: rest -> Ashes.Text.byteLength(e) + summed(rest)

let consed =
    show(Some(Other("k")) :: initial(2)) + texts(Some("a") :: initial(1)) + Ashes.Text.fromInt(total(Some(3) :: initial(1)))

let piped =
    show(3 |> initial) + texts(2 |> plain) + Ashes.Text.fromInt(1
    |> plain
    |> total)

let grouped =
    show(Some(Tail) :: evens(3)) + texts(Some("g") :: odds(2)) + Ashes.Text.fromInt(total(Some(1) :: evens(2)))

let stored =
    (let a = Held(shapes = initial(2), count = 1)
    in
        let b = Held(shapes = Some("f") :: a.shapes, count = 2)
        in
            let c = Held(shapes = Some(Other("h")) :: initial(b.count), count = 3)
            in texts(b.shapes) + show(c.shapes))

let nested =
    match down(0)(3) with
        | (xs, yss) ->
            len("x" :: xs) + len([1] :: yss) + len(["y"] :: (match down(1)(2) with
                | (_, z) -> z))

let sides =
    said(Ok("v") :: outcomes(2)) + Ashes.Text.fromInt(summed(Ok(5) :: outcomes(3))) + said(Error("e") :: rights(2)([])) + (match rights(1)([]) with
        | Error(n) :: _ -> Ashes.Text.fromInt(n + 1)
        | Ok(s) :: _ -> s
        | [] -> "")

let generic =
    (match twice("p")(2) with
        | (p, xs, _) -> p + show(xs)) + (match twice(4)(1) with
        | (n, xs, m) -> Ashes.Text.fromInt(n + total(Some(m) :: xs)))

let locals =
    show(Some(Other("l")) :: localOnes(1)) + texts(Some("m") :: localOnes(2)) + Ashes.Text.fromInt(localBoth(4))

let recursive rounds i acc =
    if i == 0
    then acc
    else
        rounds(i - 1)(acc + Ashes.Text.byteLength(show(Some(i
        |> tx
        |> Other) :: initial(i % 5)) + texts(Some(tx(i)) :: evens(i % 4)) + said(Ok(tx(i)) :: outcomes(i % 3)) + show(localOnes(i % 3))) + total(Some(i) :: passed(i % 2)))

Ashes.IO.print(consed + " " + piped + " " + grouped + " " + stored + " " + nested + " " + sides + " " + generic + " " + locals + " " + Ashes.Text.fromInt(rounds(200)(0)))
