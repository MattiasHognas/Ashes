// expect: n1+n1n2|n1n2+n1n2|n1n2n3+n1n2|n1n2none|n1n2none|n1+n1n2|n1n2+n1n2|#n1d1|n1n2d2|n1n2n3d3|none|none|n1d6|n1n2d7|#n1one|n1+n1n2|n1+n1n2n3|n1none|n1none|n1one|n1+n1n2|#n1+n11|n1n2+n12|n1n2n3+n13|n1none0|n1none0|n1+n11|n1n2+n12|#n1n2n3
// Answers that leave their other side open are collected by a loop that does not name it either.
type Err =
    | Deep(List(Str), Str)
    | Both(List(Str), List(Str))
    | Dup(Str)

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)("n" + Ashes.Text.fromInt(i) :: acc)

let j xs = Ashes.Text.join("")(xs)

let size xs = Ashes.Collection.List.length(xs)

let recursive both m xss want =
    match xss with
        | [] ->
            "none"
            |> Deep(m)
            |> Error
        | xs :: rest ->
            if size(xs) == want
            then
                m
                |> Both(xs)
                |> Error
            else both(m)(rest)(want)

let recursive deep m xss want =
    match xss with
        | [] -> Error(Dup("none"))
        | xs :: rest ->
            if size(xs) == want
            then
                let d = Deep(xs)(m)
                in Error(d)
            else deep(m)(rest)(want)

let recursive chosen m xss want =
    match xss with
        | [] ->
            "none"
            |> Deep(m)
            |> Error
        | xs :: rest ->
            match size(xs) - want with
                | 0 ->
                    if want == 1
                    then
                        "one"
                        |> Deep(xs)
                        |> Error
                    else
                        xs
                        |> Both(m)
                        |> Error
                | _ -> chosen(m)(rest)(want)

let recursive held m xss want =
    match xss with
        | [] ->
            ("none"
            |> Deep(m)
            |> Error, 0)
        | xs :: rest ->
            if size(xs) == want
            then
                (m
                |> Both(xs)
                |> Error, want)
            else held(m)(rest)(want)

let showErr e =
    match e with
        | Deep(xs, s) -> j(xs) + s
        | Both(xs, ys) -> j(xs) + "+" + j(ys)
        | Dup(s) -> s

let show r =
    match r with
        | Error(e) -> showErr(e)
        | Ok(xs) -> j(xs)

let showHeld p =
    match p with
        | (r, n) -> show(r) + Ashes.Text.fromInt(n)

let lists = [build(3)([]), build(1)([]), build(2)([])]

let recursive keepBoth i acc =
    if i == 0
    then acc
    else
        keepBoth(i - 1)(both(build(2)([]))(lists)(i % 5) :: acc)

let recursive keepDeep i acc =
    if i == 0
    then acc
    else keepDeep(i - 1)(deep("d" + Ashes.Text.fromInt(i))(lists)(i % 5) :: acc)

let recursive keepChosen i acc =
    if i == 0
    then acc
    else
        keepChosen(i - 1)(chosen(build(1)([]))(lists)(i % 5) :: acc)

let recursive keepHeld i acc =
    if i == 0
    then acc
    else
        keepHeld(i - 1)(held(build(1)([]))(lists)(i % 5) :: acc)

let recursive all acc rs =
    match rs with
        | [] -> acc
        | r :: rest -> all(acc + show(r) + "|")(rest)

let recursive allHeld acc ps =
    match ps with
        | [] -> acc
        | p :: rest -> allHeld(acc + showHeld(p) + "|")(rest)

let boths = keepBoth(7)([])

let deeps = keepDeep(7)([])

let chosens = keepChosen(7)([])

let helds = keepHeld(7)([])

Ashes.IO.print(all("")(boths) + "#" + all("")(deeps) + "#" + all("")(chosens) + "#" + allHeld("")(helds) + "#" + j(build(3)([])))
