// expect: 124/d1p1;d2p2;d3p3;none0!p4;d1p5;/4
type Err =
    | Deep(List(Str), Str)
    | Dup(Str)

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)("w" + Ashes.Text.fromInt(i) :: acc)

let recursive find xss want =
    match xss with
        | [] -> Error(Dup("none" + Ashes.Text.fromInt(want)))
        | xs :: rest ->
            if Ashes.Collection.List.length(xs) == want
            then
                "d" + Ashes.Text.fromInt(want)
                |> Deep(xs)
                |> Error
            else find(rest)(want)

let show r =
    match r with
        | Error(Deep(xs, s)) -> Ashes.Text.join("+")(xs) + s
        | Error(Dup(s)) -> s
        | Ok(xs) ->
            xs
            |> Ashes.Collection.List.length
            |> Ashes.Text.fromInt

let bare r =
    match r with
        | Error(Deep(_, s)) -> s
        | Error(Dup(s)) -> s + "!"
        | Ok(_) -> "ok"

let lists = [build(3)([]), build(1)([]), build(2)([])]

let recursive keep i acc =
    if i == 0
    then acc
    else keep(i - 1)(find(lists)(i % 5) :: acc)

let recursive pairs i acc =
    if i == 0
    then acc
    else pairs(i - 1)((find(lists)(i % 4), "p" + Ashes.Text.fromInt(i)) :: acc)

let recursive total rs acc =
    match rs with
        | [] -> acc
        | r :: rest ->
            total(rest)(acc + Ashes.Text.byteLength(show(r)))

let recursive names rs acc =
    match rs with
        | [] -> acc
        | (r, s) :: rest -> names(rest)(acc + bare(r) + s + ";")

let numbers =
    match total([Ok(["a", "b"]), Error(Dup("one"))])(0) with
        | n -> Ashes.Text.fromInt(n)

Ashes.IO.print(Ashes.Text.fromInt(total(keep(20)([]))(0)) + "/" + names(pairs(5)([]))("") + "/" + numbers)
