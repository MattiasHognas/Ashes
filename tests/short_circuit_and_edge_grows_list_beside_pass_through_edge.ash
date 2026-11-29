// expect: yes no
// A loop whose `&&` edge grows its list beside an `if` edge that hands the list on unchanged.

let recursive contains (name: Str) (xs: List(Str)) =
    match xs with
        | [] -> false
        | x :: rest -> x == name || contains(name)(rest)

let recursive distinct (xs: List(Str)) (seen: List(Str)) (skips: Int) =
    match xs with
        | [] -> skips > 0 && Ashes.Collection.List.length(seen) > 0
        | x :: rest ->
            if x == "skip"
            then distinct(rest)(seen)(skips + 1)
            else !contains("k" + x)(seen) && distinct(rest)("k" + x :: seen)(skips)

let recursive build (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else build(n - 1)(Ashes.Text.fromInt(n) :: "skip" :: acc)

let items = build(3000)([])

let word (flag: Bool) =
    if flag
    then "yes"
    else "no"

Ashes.IO.print(word(distinct(items)([])(0)) + " " + word(distinct("7" :: items)([])(0)))
