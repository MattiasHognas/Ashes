// expect: k7=70 k8=8 n9=99 31
let put (newKey: Str) (newValue: Int) =
    (let recursive go xs =
        match xs with
            | [] -> [(newKey, newValue)]
            | (k, v) :: rest ->
                if k == newKey
                then (k, newValue) :: rest
                else (k, v) :: go(rest)
    in go)

let fresh (n: Int) = [("k" + Ashes.Text.fromInt(n), n), ("k" + Ashes.Text.fromInt(n + 1), n + 1)]

let recursive churn (n: Int) acc =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: [])

let recursive show xs =
    match xs with
        | [] -> ""
        | (k, v) :: rest -> k + "=" + Ashes.Text.fromInt(v) + " " + show(rest)

let kept =
    7
    |> fresh
    |> put("k7")(70)
    |> put("n" + Ashes.Text.fromInt(9))(99)

let churned = churn(1000)([])

show(kept) + Ashes.Text.fromInt(churned + 30) |> Ashes.IO.print
