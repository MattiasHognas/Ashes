// expect: 391
let mk k v rest = (k, v) :: rest

let put (newKey: Str) (newValue: Int) =
    (let recursive go xs =
        match xs with
            | [] -> [(newKey, newValue)]
            | (k, v) :: rest ->
                if Ashes.Text.byteLength(k) == Ashes.Text.byteLength(newKey)
                then (k, newValue) :: rest
                else (k, v) :: go(rest)
    in go)

let putS (newKey: Str) (newValue: Str) =
    (let recursive go xs =
        match xs with
            | [] -> [(newKey, newValue)]
            | (k, v) :: rest ->
                if Ashes.Text.byteLength(k) == Ashes.Text.byteLength(newKey)
                then (k, newValue) :: rest
                else (k, v) :: go(rest)
    in go)

let probe (n: Int) =
    (let a =
        []
        |> put("yy")(2)
        |> put("x" + Ashes.Text.fromInt(n))(n)
    in
        let b =
            []
            |> putS("zz")("t" + Ashes.Text.fromInt(n))
            |> putS("x")("s")
        in Ashes.Collection.List.length(a) + Ashes.Collection.List.length(b))

let recursive loop (n: Int) (acc: Int) =
    if n == 0
    then acc
    else loop(n - 1)(acc + probe(n))

0
|> loop(100)
|> Ashes.Text.fromInt
|> Ashes.IO.print
