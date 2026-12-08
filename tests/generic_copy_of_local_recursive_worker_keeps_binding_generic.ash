// expect: 1 1
let put newKey newValue start =
    (let recursive go xs =
        match xs with
            | [] -> [(newKey, newValue)]
            | x :: rest ->
                if Ashes.Text.byteLength(newKey) == 1
                then x :: rest
                else x :: go(rest)
    in go(start))

let a = put("x")(1)([])

let b = put("x")("s")([])

Ashes.IO.print(Ashes.Text.fromInt(Ashes.Collection.List.length(a)) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(b)))
