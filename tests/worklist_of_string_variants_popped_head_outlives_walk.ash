// expect: src/App/Names.ash src/App/Report.ash 3
type WorkItem =
    | RootItem(Str)
    | EntryItem(Str, Int)

let recursive entryTasks (directory: Str) (names: List(Str)) (k: Int) =
    match names with
        | [] -> []
        | name :: rest -> EntryItem(directory + "/" + name)(k) :: entryTasks(directory)(rest)(k + 1)

let recursive findItem (tasks: List(WorkItem)) (n: Int) =
    match tasks with
        | [] -> RootItem("none")
        | EntryItem(path, k) :: rest ->
            if k == n
            then EntryItem(path)(k)
            else
                if Ashes.Text.startsWith(path)("src/App/")
                then findItem(rest)(n)
                else
                    findItem(entryTasks(path)(["Names.ash" + "", "Report.ash" + ""])(0))(n)
        | RootItem(p) :: rest ->
            findItem(appendTo(entryTasks(p)(["App" + ""])(7))(rest))(n)
and appendTo (xs: List(WorkItem)) (ys: List(WorkItem)) =
    match xs with
        | [] -> ys
        | x :: more -> x :: appendTo(more)(ys)

let recursive findPath (tasks: List(WorkItem)) =
    match tasks with
        | [] -> "none"
        | EntryItem(path, _) :: rest ->
            if Ashes.Text.startsWith(path)("src/App/R")
            then path
            else
                if Ashes.Text.startsWith(path)("src/App/")
                then findPath(rest)
                else
                    0
                    |> entryTasks(path)(["Names.ash" + "", "Report.ash" + ""])
                    |> findPath
        | RootItem(p) :: rest ->
            7
            |> entryTasks(p)(["App" + ""])
            |> findPath

let recursive churn (i: Int) (acc: List(Str)) =
    if i == 0
    then Ashes.Collection.List.length(acc)
    else churn(i - 1)(Ashes.Text.fromInt(i) :: acc)

let item = findItem([RootItem("s" + "rc")])(0)

let path = findPath([RootItem("s" + "rc")])

let spent = churn(1000)([])

let shown =
    match item with
        | EntryItem(p, _) -> p
        | RootItem(p) -> p

Ashes.IO.print(shown + " " + path + " " + Ashes.Text.fromInt(spent / 1000 + 2))
