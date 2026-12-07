// expect: k7=70 k8=8 k9=9 30
let recursive put (newKey: Str) (newValue: Int) xs =
    match xs with
        | [] -> [(newKey, newValue)]
        | (k, v) :: rest ->
            if k == newKey
            then (k, newValue) :: rest
            else (k, v) :: put(newKey)(newValue)(rest)

let fresh (n: Int) = [("k" + Ashes.Text.fromInt(n), n), ("k" + Ashes.Text.fromInt(n + 1), n + 1), ("k" + Ashes.Text.fromInt(n + 2), n + 2)]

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

let churned = churn(1000)([])

show(kept) + Ashes.Text.fromInt(churned + 29) |> Ashes.IO.print
